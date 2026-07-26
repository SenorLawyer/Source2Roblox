using System.Drawing;
using Source2Roblox.Textures;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class NormalMapTests
{
    [Fact]
    public void SourceTangentNormalIsConvertedToRobloxOpenGlOrientation()
    {
        using var source = new Bitmap(1, 1);
        source.SetPixel(0, 0, Color.FromArgb(255, 128, 64, 238));

        using Bitmap converted = NormalMapConverter.ToRobloxTangent(source);
        Color pixel = converted.GetPixel(0, 0);

        Assert.InRange(pixel.R, 127, 129);
        Assert.InRange(pixel.G, 190, 192);
        Assert.InRange(pixel.B, 237, 239);
    }

    [Fact]
    public void UnflaggedVtfIsNotTreatedAsANormalMap()
    {
        using var source = new Bitmap(1, 1);
        source.SetPixel(0, 0, Color.Red);

        using Bitmap? converted = NormalMapConverter.FromVtf(source, VTFFlags.None);

        Assert.Null(converted);
    }
}
