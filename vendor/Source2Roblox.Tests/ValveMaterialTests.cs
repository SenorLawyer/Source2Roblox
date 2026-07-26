using Source2Roblox.FileSystem;
using Source2Roblox.Textures;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class ValveMaterialTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "source2roblox-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void PatchInheritsThenAppliesInsertAndReplaceBlocks()
    {
        string game = CreateGame();
        WriteMaterial(game, "base.vmt", "\"LightmappedGeneric\" { \"$basetexture\" \"base/color\" \"$surfaceprop\" \"metal\" }");
        WriteMaterial(game, "patched.vmt", "\"Patch\" { \"include\" \"materials/base.vmt\" \"insert\" { \"$detail\" \"detail/grain\" \"$basetexture\" \"ignored\" } \"replace\" { \"$basetexture\" \"custom/color\" \"$bumpmap\" \"custom/normal\" } }");

        using var mount = new GameMount(game);
        var material = new ValveMaterial("patched", mount);

        Assert.Equal("LightmappedGeneric", material.Shader, ignoreCase: true);
        Assert.Equal("materials/custom/color.vtf", material.DiffusePath);
        Assert.Equal("materials/detail/grain.vtf", material.DetailPath);
        Assert.Equal("materials/custom/normal.vtf", material.BumpPath);
        Assert.Equal(RobloxFiles.Enums.Material.Metal, material.Material);
    }

    [Fact]
    public void PatchCycleFailsWithMaterialPaths()
    {
        string game = CreateGame();
        WriteMaterial(game, "a.vmt", "\"Patch\" { \"include\" \"b\" }");
        WriteMaterial(game, "b.vmt", "\"Patch\" { \"include\" \"a\" }");

        using var mount = new GameMount(game);
        InvalidDataException error = Assert.Throws<InvalidDataException>(() => new ValveMaterial("a", mount));

        Assert.Contains("materials/a.vmt", error.Message);
        Assert.Contains("materials/b.vmt", error.Message);
    }

    [Fact]
    public void StaticMaterialFlagsAndTransformsAreRetained()
    {
        string game = CreateGame();
        WriteMaterial(game, "flags.vmt", "\"UnlitGeneric\" { \"$basetexture\" \"custom/color\" \"$alpha\" \"0.5\" \"$additive\" \"1\" \"$selfillum\" \"1\" \"$basetexturetransform\" \"center .5 .5 scale 2 3 rotate 45 translate .1 .2\" }");

        using var mount = new GameMount(game);
        var material = new ValveMaterial("flags", mount);

        Assert.Equal(0.5f, material.Alpha, 3);
        Assert.True(material.Additive);
        Assert.True(material.SelfIllum);
        Assert.Equal(2f, material.BaseTextureTransform.ScaleX);
        Assert.Equal(3f, material.BaseTextureTransform.ScaleY);
        Assert.Equal(45f, material.BaseTextureTransform.Rotation);
    }

    private string CreateGame()
    {
        string game = Path.Combine(_root, "portal");
        Directory.CreateDirectory(Path.Combine(game, "materials"));
        File.WriteAllText(Path.Combine(game, "gameinfo.txt"), "\"GameInfo\" { \"FileSystem\" { \"SearchPaths\" { \"Game\" \"|gameinfo_path|.\" } } }");
        return game;
    }

    private static void WriteMaterial(string game, string name, string content)
    {
        File.WriteAllText(Path.Combine(game, "materials", name), content);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
