using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

using ValveKeyValue;
using Source2Roblox.FileSystem;
using System.Linq;
using RobloxFiles.Enums;
using System.Diagnostics;
using System.Text;
using System.Globalization;

namespace Source2Roblox.Textures
{
    public sealed class TextureTransform
    {
        public float CenterX { get; set; } = 0.5f;
        public float CenterY { get; set; } = 0.5f;
        public float ScaleX { get; set; } = 1f;
        public float ScaleY { get; set; } = 1f;
        public float Rotation { get; set; }
        public float TranslateX { get; set; }
        public float TranslateY { get; set; }
    }

    public class ValveMaterial
    {
        private static readonly KVSerializer vmtHelper = KVSerializer.Create(KVSerializationFormat.KeyValues1Text);
        private static readonly Dictionary<string, Image> handledFiles = new Dictionary<string, Image>();
        private readonly GameMount Game;

        public string[] DiffusePaths = new string[2];
        public int DiffuseIndex = 0;

        public string DetailPath;
        public string BumpPath;
        public string IrisPath;
        public string Shader;

        public bool EnvMap = false;
        public bool NoAlpha = true;
        public bool Additive = false;
        public bool SelfIllum = false;
        public bool SelfShadowedBump = false;
        public float Alpha = 1f;
        public TextureTransform BaseTextureTransform = new TextureTransform();
        public TextureTransform DetailTextureTransform = new TextureTransform();
        public Material Material = Material.Plastic;

        public string DiffusePath => DiffusePaths[DiffuseIndex];

        public Image SaveVTF(string path, string rootDir, bool? noAlpha = null)
        {
            if (string.IsNullOrEmpty(path))
                return null;

            var info = new FileInfo(path);

            string fileName = info.Name;
            string matDir = path.Replace(fileName, "");
            rootDir = Path.Combine(rootDir, matDir);

            if (!Directory.Exists(rootDir))
                Directory.CreateDirectory(rootDir);

            string filePath = Path
                .Combine(rootDir, fileName)
                .Replace(".vtf", ".png");
            bool isBumpMap = string.Equals(path, BumpPath, StringComparison.OrdinalIgnoreCase);
            string cacheKey = path + (isBumpMap ? (SelfShadowedBump ? "|ssbump" : "|normal") : "|color");

            if (handledFiles.ContainsKey(filePath))
                return handledFiles[filePath];

            if (!handledFiles.TryGetValue(cacheKey, out Image bitmap))
            {
                if (File.Exists(filePath))
                {
                    var preload = Image.FromFile(filePath);
                    handledFiles[filePath] = preload;
                    handledFiles[cacheKey] = preload;

                    Console.WriteLine($"\tPreloaded {path}");
                    return preload;
                }

                // TODO: Implement Pakfile Lump.
                Console.WriteLine($"\tReading {path}");

                if (!GameMount.HasFile(path, Game))
                {
                    Console.WriteLine($"\t\tImage not found!");
                    return null;
                }

                using (var vtfStream = GameMount.OpenRead(path, Game))
                using (var vtfReader = new BinaryReader(vtfStream))
                {
                    var vtf = new VTFFile(vtfReader, noAlpha ?? NoAlpha);
                    bitmap = vtf.HighResImage;

                    if (isBumpMap)
                    {
                        if (SelfShadowedBump)
                        {
                            string sourcePath = Path.Combine(
                                Path.GetDirectoryName(filePath) ?? rootDir,
                                Path.GetFileNameWithoutExtension(filePath) + "_SOURCE.png"
                            );
                            var normalMap = SSBump.ToNormalMap(bitmap);
                            bitmap.Save(sourcePath);
                            bitmap = normalMap;
                        }
                        else
                        {
                            bitmap = NormalMapConverter.ToRobloxTangent(bitmap);
                        }
                    }

                    handledFiles[cacheKey] = bitmap;
                }
            }

            bitmap.Save(filePath);
            handledFiles[filePath] = bitmap;

            Console.WriteLine($"\tWrote {filePath}");
            return bitmap;
        }

        private static string ReadVtfPath(string path)
        {
            if (!path.StartsWith("materials/"))
                path = $"materials/{path}";

            if (!path.EndsWith(".vtf"))
                path = $"{path}.vtf";

            return path;
        }

        private static TextureTransform ReadTransform(string value)
        {
            var result = new TextureTransform();
            string[] tokens = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

            float ReadNumber(int index, float fallback)
            {
                return index < tokens.Length &&
                    float.TryParse(tokens[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                    ? parsed
                    : fallback;
            }

            for (int i = 0; i < tokens.Length; i++)
            {
                switch (tokens[i].ToLowerInvariant())
                {
                    case "center":
                        result.CenterX = ReadNumber(i + 1, result.CenterX);
                        result.CenterY = ReadNumber(i + 2, result.CenterY);
                        i += 2;
                        break;
                    case "scale":
                        result.ScaleX = ReadNumber(i + 1, result.ScaleX);
                        result.ScaleY = ReadNumber(i + 2, result.ScaleY);
                        i += 2;
                        break;
                    case "rotate":
                        result.Rotation = ReadNumber(i + 1, result.Rotation);
                        i += 1;
                        break;
                    case "translate":
                        result.TranslateX = ReadNumber(i + 1, result.TranslateX);
                        result.TranslateY = ReadNumber(i + 2, result.TranslateY);
                        i += 2;
                        break;
                }
            }

            return result;
        }

        private void ReadEntry(KVObject entry)
        {
            string key = entry.Name.ToLowerInvariant();
            var value = entry.Value.ToString();

            switch (key)
            {
                case ">=dx90_20b":
                {
                    foreach (var child in entry.Children)
                        ReadEntry(child);

                    break;
                }
                case "$basetexture":
                {
                    DiffusePaths[0] = ReadVtfPath(value);
                    break;
                }
                case "$basetexture2":
                {
                    DiffusePaths[1] = ReadVtfPath(value);
                    break;
                }
                case "$basetexturetransform":
                {
                    BaseTextureTransform = ReadTransform(value);
                    break;
                }
                case "$detailtexturetransform":
                {
                    DetailTextureTransform = ReadTransform(value);
                    break;
                }
                case "$detail":
                {
                    DetailPath = ReadVtfPath(value);
                    break;
                }
                case "$detailblendmode":
                {
                    if (value == "4")
                    {
                        var temp = DetailPath;
                        DetailPath = DiffusePath;
                        DiffusePaths[0] = temp;
                    }

                    break;
                }
                case "$bumpmap":
                case "$normalmap":
                {
                    BumpPath = ReadVtfPath(value);
                    break;
                }
                case "$selfillum":
                {
                    SelfIllum = (value == "1");
                    break;
                }
                case "$envmap":
                {
                    EnvMap = true;
                    break;
                }
                case "$ssbump":
                {
                    SelfShadowedBump = true;
                    break;
                }
                case "$alphatest":
                case "$translucent":
                {
                    NoAlpha = (value != "1");
                    break;
                }
                case "$alpha":
                {
                    if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float alpha))
                    {
                        Alpha = Math.Max(0f, Math.Min(1f, alpha));
                        NoAlpha = NoAlpha && Alpha >= 1f;
                    }

                    break;
                }
                case "$additive":
                {
                    Additive = (value == "1");
                    break;
                }
                case "$iris":
                {
                    IrisPath = ReadVtfPath(value);
                    break;
                }
                case "$surfaceprop":
                {
                    switch (value.ToLowerInvariant())
                    {
                        case "brick":
                        {
                            Material = Material.Brick;
                            break;
                        }

                        case "concrete":
                        case "concrete_block":
                        {
                            Material = Material.Concrete;
                            break;
                        }

                        case "baserock":
                        case "boulder":
                        case "gravel":
                        case "rock":
                        {
                            Material = Material.Slate;
                            break;
                        }

                        case "canister":
                        case "chain":
                        case "chainlink":
                        case "combine_metal":
                        case "crowbar":
                        case "floating_metal_barrel":
                        case "grenade":
                        case "metal":
                        case "metal_barrel":
                        case "metal_bouncy":
                        case "metal_box":
                        case "metal_seafloorcar":
                        case "metalgrate":
                        case "metalpanel":
                        case "metalvent":
                        case "metalvehicle":
                        case "paintcan":
                        case "popcan":
                        case "roller":
                        case "slipperymetal":
                        case "solidmetal":
                        case "strider":
                        case "weapon":
                        {
                            Material = Material.Metal;
                            break;
                        }

                        case "wood":
                        case "wood_box":
                        case "wood_crate":
                        case "wood_furniture":
                        case "wood_lowdensity":
                        case "wood_plank":
                        case "wood_panel":
                        case "wood_solid":
                        {
                            Material = Material.Wood;
                            break;
                        }

                        case "glass":
                        case "glassbottle":
                        case "combine_glass":
                        {
                            Material = Material.Glass;
                            break;
                        }

                        case "slime":
                        case "water":
                        case "wade":
                        case "puddle":
                        case "slipperyslime":
                        {
                            Material = Material.Water;
                            break;
                        }

                        case "ice":
                        {
                            Material = Material.Glacier;
                            break;
                        }

                        case "snow":
                        {
                            Material = Material.Snow;
                            break;
                        }

                        case "grass":
                        {
                            Material = Material.Grass;
                            break;
                        }

                        case "dirt":
                        case "mud":
                        {
                            Material = Material.Mud;
                            break;
                        }

                        case "sand":
                        case "quicksand":
                        {
                            Material = Material.Sand;
                            break;
                        }

                        case "ceiling_tile":
                        case "computer":
                        case "pottery":
                        case "tile":
                        {
                            Material = Material.Marble;
                            break;
                        }

                        case "carpet":
                        case "paper":
                        case "papercup":
                        case "cardboard":
                        case "rubber":
                        case "rubbertire":
                        case "slidingrubbertire":
                        case "slidingrubbertire_front":
                        case "slidingrubbertire_rear":
                        case "jeeptire":
                        case "brakingrubbertire":
                        {
                            Material = Material.Fabric;
                            break;
                        }

                        case "asphalt":
                        {
                            Material = Material.Asphalt;
                            break;
                        }
                    }

                    break;
                }
            }   
        }

        private sealed class MaterialDocument
        {
            public string Shader;
            public Dictionary<string, KVObject> Entries =
                new Dictionary<string, KVObject>(StringComparer.OrdinalIgnoreCase);
        }

        private static string ReadVmtPath(string path)
        {
            path = Program.CleanPath(path.Trim().Trim('"'));
            if (!path.StartsWith("materials"))
                path = "materials/" + path;

            if (!path.EndsWith(".vmt"))
                path += ".vmt";

            return path;
        }

        private KVObject ParseVmt(string path)
        {
            using var stream = Game.OpenRead(path);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] content = memory.ToArray();
            int start = 0;

            while (start < content.Length && content[start] == 0xFF)
                start++;

            string data = Encoding.UTF8.GetString(content, start, content.Length - start);
            var cleaned = new StringBuilder();

            using (var reader = new StringReader(data))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Count(ch => ch == '"') % 2 == 0)
                        cleaned.AppendLine(line);
                    else
                        Program.Emit("warning", $"Ignoring malformed VMT field in {path}.", new { path, line });
                }
            }

            using var parsed = new MemoryStream(Encoding.UTF8.GetBytes(cleaned.ToString()));
            return vmtHelper.Deserialize(parsed);
        }

        private MaterialDocument LoadDocument(string path, List<string> stack)
        {
            path = ReadVmtPath(path);
            int cycleStart = stack.FindIndex(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            if (cycleStart >= 0)
            {
                string cycle = string.Join(" -> ", stack.Skip(cycleStart).Concat(new[] { path }));
                throw new InvalidDataException($"VMT Patch include cycle: {cycle}");
            }

            if (!Game.HasFile(path))
                throw new FileNotFoundException($"VMT include was not found: {path}", path);

            stack.Add(path);
            try
            {
                KVObject root = ParseVmt(path);
                if (!string.Equals(root.Name, "Patch", StringComparison.OrdinalIgnoreCase))
                {
                    var direct = new MaterialDocument { Shader = root.Name };
                    foreach (KVObject entry in root.Children)
                        direct.Entries[entry.Name] = entry;
                    return direct;
                }

                KVObject include = root.Children.FirstOrDefault(child =>
                    string.Equals(child.Name, "include", StringComparison.OrdinalIgnoreCase));
                string includePath = include?.Value?.ToString();
                if (string.IsNullOrWhiteSpace(includePath))
                    throw new InvalidDataException($"VMT Patch is missing an include: {path}");

                MaterialDocument inherited = LoadDocument(includePath, stack);
                var result = new MaterialDocument
                {
                    Shader = inherited.Shader,
                    Entries = new Dictionary<string, KVObject>(inherited.Entries, StringComparer.OrdinalIgnoreCase)
                };

                KVObject insert = root.Children.FirstOrDefault(child =>
                    string.Equals(child.Name, "insert", StringComparison.OrdinalIgnoreCase));
                foreach (KVObject entry in insert?.Children ?? Enumerable.Empty<KVObject>())
                {
                    if (!result.Entries.ContainsKey(entry.Name))
                        result.Entries[entry.Name] = entry;
                }

                KVObject replace = root.Children.FirstOrDefault(child =>
                    string.Equals(child.Name, "replace", StringComparison.OrdinalIgnoreCase));
                foreach (KVObject entry in replace?.Children ?? Enumerable.Empty<KVObject>())
                    result.Entries[entry.Name] = entry;

                return result;
            }
            finally
            {
                stack.RemoveAt(stack.Count - 1);
            }
        }

        public ValveMaterial(string path, GameMount game = null)
        {
            path = ReadVmtPath(path);

            Game = game ?? Program.GameMount;

            if (Game == null || !Game.HasFile(path))
            {
                Program.Emit("warning", $"Material was not found: {path}", new
                {
                    path,
                    searchedMounts = Game?.SearchedMounts ?? Array.Empty<string>()
                });
                return;
            }

            MaterialDocument document = LoadDocument(path, new List<string>());
            Shader = document.Shader;

            if (string.Equals(Shader, "lightmappedgeneric", StringComparison.OrdinalIgnoreCase))
                NoAlpha = true;

            foreach (KVObject entry in document.Entries.Values)
                ReadEntry(entry);
        }
    }

}
