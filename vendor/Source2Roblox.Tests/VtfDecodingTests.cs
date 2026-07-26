using System.Drawing;
using Source2Roblox.Textures;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class VtfDecodingTests
{
    public static TheoryData<VTFImageFormat, byte, byte, byte, byte, byte[]> CommonFormats => new()
    {
        { VTFImageFormat.RGB565, 255, 0, 0, 255, new byte[] { 0x00, 0xF8 } },
        { VTFImageFormat.BGR565, 0, 0, 255, 255, new byte[] { 0x00, 0xF8 } },
        { VTFImageFormat.IA88, 64, 64, 64, 128, new byte[] { 0x40, 0x80 } },
        { VTFImageFormat.A8, 255, 255, 255, 128, new byte[] { 0x80 } },
        { VTFImageFormat.BGRX5551, 255, 0, 0, 255, new byte[] { 0x3E, 0x00 } },
        { VTFImageFormat.BGRA4444, 255, 0, 0, 255, new byte[] { 0xFF, 0x00 } },
        { VTFImageFormat.UVWQ8888, 10, 20, 30, 40, new byte[] { 10, 20, 30, 40 } },
        { VTFImageFormat.UVLX8888, 10, 20, 30, 255, new byte[] { 10, 20, 30, 0 } },
        { VTFImageFormat.RGBA16161616, 255, 128, 0, 64, new byte[] { 0xFF, 0xFF, 0x80, 0x80, 0, 0, 0x40, 0x40 } },
    };

    [Theory]
    [MemberData(nameof(CommonFormats))]
    public void CommonUncompressedFormatsDecode(
        VTFImageFormat format,
        byte red,
        byte green,
        byte blue,
        byte alpha,
        byte[] encoded)
    {
        using var stream = CreateSinglePixelVtf(format, encoded);
        using var reader = new BinaryReader(stream);
        var vtf = new VTFFile(reader);
        using var image = Assert.IsType<Bitmap>(vtf.HighResImage);

        Assert.Equal(Color.FromArgb(alpha, red, green, blue), image.GetPixel(0, 0));
    }

    public static TheoryData<VTFImageFormat, byte[]> BluescreenFormats => new()
    {
        { VTFImageFormat.RGB888_BLUESCREEN, new byte[] { 0, 0, 255 } },
        { VTFImageFormat.BGR888_BLUESCREEN, new byte[] { 255, 0, 0 } },
    };

    [Theory]
    [MemberData(nameof(BluescreenFormats))]
    public void BluescreenFormatsMakeKeyColorTransparent(VTFImageFormat format, byte[] encoded)
    {
        using var stream = CreateSinglePixelVtf(format, encoded);
        using var reader = new BinaryReader(stream);
        var vtf = new VTFFile(reader);
        using var image = Assert.IsType<Bitmap>(vtf.HighResImage);

        Assert.Equal(0, image.GetPixel(0, 0).A);
    }

    [Fact]
    public void Uv88FlatNormalDecodesToTangentSpaceBlue()
    {
        using var stream = CreateSinglePixelVtf(VTFImageFormat.UV88, 128, 128);
        using var reader = new BinaryReader(stream);
        var vtf = new VTFFile(reader);
        using var image = Assert.IsType<Bitmap>(vtf.HighResImage);

        Color pixel = image.GetPixel(0, 0);

        Assert.InRange(pixel.R, 127, 129);
        Assert.InRange(pixel.G, 127, 129);
        Assert.InRange(pixel.B, 254, 255);
    }

    [Fact]
    public void UnsupportedPalettedTextureFailsInsteadOfReturningBlack()
    {
        using var stream = CreateSinglePixelVtf(VTFImageFormat.P8, 0);
        using var reader = new BinaryReader(stream);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => new VTFFile(reader));

        Assert.Contains("P8", error.Message);
    }

    [Fact]
    public void UnsupportedHdrTextureFailsExplicitly()
    {
        using var stream = CreateSinglePixelVtf(VTFImageFormat.RGBA16161616F, new byte[8]);
        using var reader = new BinaryReader(stream);

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => new VTFFile(reader));

        Assert.Contains("HDR", error.Message);
    }

    private static MemoryStream CreateSinglePixelVtf(VTFImageFormat format, params byte[] pixel)
    {
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(new byte[] { 0x56, 0x54, 0x46, 0x00 });
            writer.Write((uint)7);
            writer.Write((uint)2);
            writer.Write((uint)80);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write((uint)0);
            writer.Write((ushort)1);
            writer.Write((ushort)0);
            writer.Write(new byte[4]);
            writer.Write(0f);
            writer.Write(0f);
            writer.Write(1f);
            writer.Write(new byte[4]);
            writer.Write(1f);
            writer.Write((uint)format);
            writer.Write((byte)1);
            writer.Write(uint.MaxValue);
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write(new byte[15]);
            writer.Write(pixel);
        }

        stream.Position = 0;
        return stream;
    }
}
