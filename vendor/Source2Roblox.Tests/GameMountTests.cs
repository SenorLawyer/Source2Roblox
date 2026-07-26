using System.IO.Compression;
using Source2Roblox.FileSystem;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class GameMountTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void OrderedCustomRootsWinWithCaseInsensitiveVirtualPaths()
    {
        string game = CreateGame();
        string first = CreateAssetRoot("first", "materials/custom/tile.vmt", "first");
        string second = CreateAssetRoot("second", "materials/custom/tile.vmt", "second");
        File.WriteAllText(Path.Combine(game, "materials", "custom", "tile.vmt"), "game");

        using var mount = new GameMount(game, new[] { first, second });

        Assert.Equal("first", ReadAll(mount.OpenRead("MATERIALS/CUSTOM/TILE.VMT")));
    }

    [Fact]
    public void CurrentMapPakWinsOverGameLooseFilesButNotCustomRoots()
    {
        string game = CreateGame();
        string custom = CreateAssetRoot("custom", "materials/test.vmt", "custom");
        File.WriteAllText(Path.Combine(game, "materials", "test.vmt"), "game");

        using var pakBuffer = new MemoryStream();
        using (var writerArchive = new ZipArchive(pakBuffer, ZipArchiveMode.Create, leaveOpen: true))
        using (StreamWriter writer = new(writerArchive.CreateEntry("materials/test.vmt").Open()))
            writer.Write("pak");
        pakBuffer.Position = 0;
        using var archive = new ZipArchive(pakBuffer, ZipArchiveMode.Read, leaveOpen: true);

        using var withoutCustom = new GameMount(game);
        withoutCustom.BindZipArchive("map", archive);
        Assert.Equal("pak", ReadAll(withoutCustom.OpenRead("materials/test.vmt")));

        using var withCustom = new GameMount(game, new[] { custom });
        withCustom.BindZipArchive("map", archive);
        Assert.Equal("custom", ReadAll(withCustom.OpenRead("materials/test.vmt")));
    }

    [Fact]
    public void SelectedMaterialsFolderMapsToMaterialsVirtualRoot()
    {
        string game = CreateGame();
        string root = Path.Combine(_root, "loose", "materials");
        Directory.CreateDirectory(Path.Combine(root, "props"));
        File.WriteAllText(Path.Combine(root, "props", "crate.vmt"), "crate");

        using var mount = new GameMount(game, new[] { root });

        Assert.Equal("crate", ReadAll(mount.OpenRead("materials/props/crate.vmt")));
    }

    [Fact]
    public void MissingAssetReportsEverySearchedMount()
    {
        string game = CreateGame();
        string custom = CreateAssetRoot("custom", "materials/present.vmt", "present");
        using var mount = new GameMount(game, new[] { custom });

        FileNotFoundException error = Assert.Throws<FileNotFoundException>(() => mount.OpenRead("materials/missing.vmt"));

        Assert.Contains("custom", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("game loose", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private string CreateGame()
    {
        string game = Path.Combine(_root, "portal");
        Directory.CreateDirectory(Path.Combine(game, "materials", "custom"));
        File.WriteAllText(Path.Combine(game, "gameinfo.txt"), "\"GameInfo\" { \"FileSystem\" { \"SearchPaths\" { \"Game\" \"|gameinfo_path|.\" } } }");
        return game;
    }

    private string CreateAssetRoot(string name, string relativePath, string content)
    {
        string root = Path.Combine(_root, name);
        string path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return root;
    }

    private static string ReadAll(Stream stream)
    {
        using (stream)
        using (var reader = new StreamReader(stream))
            return reader.ReadToEnd();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
