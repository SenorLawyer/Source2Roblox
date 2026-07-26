using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ValveKeyValue;

namespace Source2Roblox.FileSystem
{
    public sealed class GameMount : IDisposable
    {
        private const int CustomPriority = 0;
        private const int MapPakPriority = 1;
        private const int GameLoosePriority = 2;
        private const int GameVpkPriority = 3;

        private interface IAssetMount : IDisposable
        {
            string Description { get; }
            int Priority { get; }
            int Order { get; }
            bool HasFile(string virtualPath);
            Stream OpenRead(string virtualPath);
        }

        private sealed class DirectoryMount : IAssetMount
        {
            private readonly Dictionary<string, string> _files;

            public string Description { get; }
            public int Priority { get; }
            public int Order { get; }

            public DirectoryMount(string root, string virtualPrefix, string description, int priority, int order)
            {
                Description = description;
                Priority = priority;
                Order = order;
                _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                    string virtualPath = string.IsNullOrEmpty(virtualPrefix)
                        ? relative
                        : virtualPrefix.TrimEnd('/') + "/" + relative;
                    _files[Program.CleanPath(virtualPath)] = file;
                }
            }

            public bool HasFile(string virtualPath) => _files.ContainsKey(virtualPath);

            public Stream OpenRead(string virtualPath) => File.OpenRead(_files[virtualPath]);

            public void Dispose() { }
        }

        private sealed class VpkMount : IAssetMount
        {
            private readonly VPKFile _vpk;

            public string Description { get; }
            public int Priority { get; }
            public int Order { get; }

            public VpkMount(VPKFile vpk, string description, int priority, int order)
            {
                _vpk = vpk;
                Description = description;
                Priority = priority;
                Order = order;
            }

            public bool HasFile(string virtualPath) => _vpk.HasFile(virtualPath);
            public Stream OpenRead(string virtualPath) => _vpk.OpenRead(virtualPath);
            public void Dispose() => _vpk.Dispose();
        }

        public readonly string GameDir;
        public readonly string GameName;

        private readonly List<IAssetMount> _mounts = new List<IAssetMount>();
        private readonly Dictionary<string, IAssetMount> _routing =
            new Dictionary<string, IAssetMount>(StringComparer.OrdinalIgnoreCase);
        private int _nextOrder;

        private static readonly KVSerializer GameInfoHelper =
            KVSerializer.Create(KVSerializationFormat.KeyValues1Text);

        public IReadOnlyList<string> SearchedMounts => _mounts
            .OrderBy(mount => mount.Priority)
            .ThenBy(mount => mount.Order)
            .Select(mount => mount.Description)
            .ToList();

        public GameMount(string gameInfoPath, IEnumerable<string> customRoots = null)
        {
            if (!gameInfoPath.EndsWith("gameinfo.txt", StringComparison.OrdinalIgnoreCase))
                gameInfoPath = Path.Combine(gameInfoPath, "gameinfo.txt");

            var gameFileInfo = new FileInfo(gameInfoPath);
            var dirInfo = gameFileInfo.Directory
                ?? throw new DirectoryNotFoundException($"Invalid game path: {gameInfoPath}");
            string gameRoot = dirInfo.Parent?.FullName ?? dirInfo.FullName;

            GameName = dirInfo.Name;
            GameDir = dirInfo.FullName;

            Console.WriteLine($"Loading game mount {gameInfoPath}...");

            foreach (string customRoot in customRoots ?? Enumerable.Empty<string>())
                MountCustomRoot(customRoot);

            KVObject gameInfo;
            using (var infoStream = File.OpenRead(gameInfoPath))
                gameInfo = GameInfoHelper.Deserialize(infoStream);

            var gameLooseRoots = new List<string>();
            var gameVpkPaths = new List<string>();
            KVObject fileSystem = GetChild(gameInfo, "FileSystem");
            IEnumerable<KVObject> searchPaths = GetChildren(GetChild(fileSystem, "SearchPaths"));

            foreach (KVObject path in searchPaths)
            {
                string expanded = ExpandSearchPath(path.Value?.ToString() ?? "", gameRoot, GameDir);
                expanded = expanded.TrimEnd('*').TrimEnd('/', '\\');

                if (expanded.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
                {
                    gameVpkPaths.Add(expanded);
                    continue;
                }

                if (!Directory.Exists(expanded))
                    continue;

                gameLooseRoots.Add(expanded);
                gameVpkPaths.AddRange(Directory.EnumerateFiles(expanded, "*_dir.vpk", SearchOption.TopDirectoryOnly));
            }

            if (!gameLooseRoots.Contains(GameDir, StringComparer.OrdinalIgnoreCase))
                gameLooseRoots.Insert(0, GameDir);

            foreach (string root in gameLooseRoots.Distinct(StringComparer.OrdinalIgnoreCase))
                AddDirectoryMount(root, "", $"game loose: {root}", GameLoosePriority);

            foreach (string path in gameVpkPaths.Distinct(StringComparer.OrdinalIgnoreCase))
                AddVpkMount(path, $"game VPK: {path}", GameVpkPriority);

            Console.WriteLine("Ready!");
        }

        private static KVObject GetChild(KVObject parent, string name)
        {
            return parent?.Children.FirstOrDefault(child =>
                string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private static IEnumerable<KVObject> GetChildren(KVObject parent)
        {
            return parent?.Children ?? Enumerable.Empty<KVObject>();
        }

        private static string ExpandSearchPath(string value, string gameRoot, string gameDir)
        {
            value = value.Trim().Trim('"');

            if (value.StartsWith("|all_source_engine_paths|", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(gameRoot, value.Substring("|all_source_engine_paths|".Length).TrimStart('/', '\\'));

            if (value.StartsWith("|gameinfo_path|", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(gameDir, value.Substring("|gameinfo_path|".Length).TrimStart('/', '\\'));

            return Path.IsPathRooted(value) ? value : Path.Combine(gameRoot, value);
        }

        private void MountCustomRoot(string rawPath)
        {
            string path = (rawPath ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(path))
                return;

            if (File.Exists(path) && path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
            {
                AddVpkMount(path, $"custom VPK: {path}", CustomPriority);
                return;
            }

            if (!Directory.Exists(path))
            {
                Program.Emit("warning", $"Skipped missing custom asset root: {path}");
                return;
            }

            var selected = new DirectoryInfo(path);
            DirectoryInfo materials = FindMaterialsAncestor(selected);

            if (materials != null)
            {
                string suffix = Path.GetRelativePath(materials.FullName, selected.FullName).Replace('\\', '/');
                string prefix = suffix == "." ? "materials" : "materials/" + suffix;
                AddDirectoryMount(path, prefix, $"custom loose: {path}", CustomPriority);
            }
            else if (Directory.Exists(Path.Combine(path, "materials")))
            {
                AddDirectoryMount(path, "", $"custom mod root: {path}", CustomPriority);
            }
            else
            {
                AddDirectoryMount(path, "", $"custom loose: {path}", CustomPriority);
                AddDirectoryMount(path, "materials/" + selected.Name, $"custom material subtree: {path}", CustomPriority);
            }

            foreach (string vpk in Directory.EnumerateFiles(path, "*_dir.vpk", SearchOption.TopDirectoryOnly))
                AddVpkMount(vpk, $"custom VPK: {vpk}", CustomPriority);
        }

        private static DirectoryInfo FindMaterialsAncestor(DirectoryInfo directory)
        {
            for (DirectoryInfo current = directory; current != null; current = current.Parent)
            {
                if (string.Equals(current.Name, "materials", StringComparison.OrdinalIgnoreCase))
                    return current;
            }

            return null;
        }

        private void AddDirectoryMount(string root, string prefix, string description, int priority)
        {
            if (!Directory.Exists(root))
                return;

            _mounts.Add(new DirectoryMount(root, Program.CleanPath(prefix), description, priority, _nextOrder++));
            _routing.Clear();
        }

        private void AddVpkMount(string path, string description, int priority)
        {
            string basePath = path.Replace('\\', '/');
            if (basePath.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase))
                basePath = basePath.Substring(0, basePath.Length - "_dir.vpk".Length);
            else if (basePath.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
                basePath = basePath.Substring(0, basePath.Length - ".vpk".Length);

            var vpk = new VPKFile(basePath);
            if (!vpk.Mounted)
            {
                vpk.Dispose();
                return;
            }

            _mounts.Add(new VpkMount(vpk, description, priority, _nextOrder++));
            _routing.Clear();
        }

        public void BindZipArchive(string name, ZipArchive archive)
        {
            if (archive == null)
                throw new ArgumentNullException(nameof(archive));

            _mounts.Add(new VpkMount(new VPKFile(archive), $"current BSP pak: {name}", MapPakPriority, _nextOrder++));
            _routing.Clear();
        }

        public static void BindZipArchive(string name, ZipArchive archive, GameMount game = null)
        {
            (game ?? Program.GameMount)?.BindZipArchive(name, archive);
        }

        private IAssetMount GetRouting(string path)
        {
            path = Program.CleanPath(path);

            if (_routing.TryGetValue(path, out IAssetMount cached) && cached.HasFile(path))
                return cached;

            IAssetMount route = _mounts
                .OrderBy(mount => mount.Priority)
                .ThenBy(mount => mount.Order)
                .FirstOrDefault(mount => mount.HasFile(path));

            if (route != null)
                _routing[path] = route;

            return route;
        }

        public bool HasFile(string path) => GetRouting(path) != null;

        public Stream OpenRead(string path)
        {
            string virtualPath = Program.CleanPath(path);
            IAssetMount route = GetRouting(virtualPath);

            if (route == null)
            {
                string searched = string.Join(Environment.NewLine + "  - ", SearchedMounts);
                throw new FileNotFoundException(
                    $"Couldn't find asset '{virtualPath}'. Searched mounts:{Environment.NewLine}  - {searched}",
                    virtualPath);
            }

            Console.WriteLine($"Opening {virtualPath} from {route.Description}");
            return route.OpenRead(virtualPath);
        }

        public static bool HasFile(string path, GameMount game = null)
        {
            game = game ?? Program.GameMount;
            return game != null ? game.HasFile(path) : File.Exists(path);
        }

        public static Stream OpenRead(string path, GameMount game = null)
        {
            game = game ?? Program.GameMount;
            return game != null ? game.OpenRead(path) : File.OpenRead(path);
        }

        public static string GetGameName(GameMount game = null) => (game ?? Program.GameMount)?.GameName;

        public void Dispose()
        {
            foreach (IAssetMount mount in _mounts)
                mount.Dispose();

            _mounts.Clear();
            _routing.Clear();
        }
    }
}
