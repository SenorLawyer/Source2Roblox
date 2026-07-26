using RobloxFiles.DataTypes;
using Source2Roblox.World.Types;
using Xunit;

namespace Source2Roblox.Tests;

public sealed class OverlayTests
{
    [Fact]
    public void StandardV20RecordParsesFacesUvsBasisAndRenderOrder()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(42);
            writer.Write((ushort)7);
            writer.Write((ushort)((2 << 14) | 2));
            writer.Write(3);
            writer.Write(9);
            for (int i = 2; i < 64; i++) writer.Write(0);
            writer.Write(0.1f); writer.Write(0.9f);
            writer.Write(0.2f); writer.Write(0.8f);
            WriteVector(writer, new Vector3(-1, -1, 1));
            WriteVector(writer, new Vector3(-1, 1, 1));
            WriteVector(writer, new Vector3(1, 1, 1));
            WriteVector(writer, new Vector3(1, -1, 1));
            WriteVector(writer, new Vector3(0, 0, 1));
            WriteVector(writer, new Vector3(0, 0, -1));
        }
        stream.Position = 0;

        var overlay = new Overlay(new BinaryReader(stream));

        Assert.Equal(42, overlay.Id);
        Assert.Equal(7, overlay.TextureInfo);
        Assert.Equal(2, overlay.RenderOrder);
        Assert.Equal(new[] { 3, 9 }, overlay.FaceIndices);
        Assert.Equal(0.1f, overlay.UMin);
        Assert.Equal(0.8f, overlay.VMax);
        Assert.Equal(352, stream.Length);
    }

    [Fact]
    public void ProjectedQuadClipsAgainstFaceAndPreservesInterpolatedUvs()
    {
        var overlay = Overlay.CreateForTesting(
            new[]
            {
                new Vector3(-2, -2, 1),
                new Vector3(-2, 2, 1),
                new Vector3(2, 2, 1),
                new Vector3(2, -2, 1),
            },
            new Vector3(0, 0, -1),
            0, 1, 0, 1);
        var face = new[]
        {
            new Vector3(-1, -1, 0),
            new Vector3(1, -1, 0),
            new Vector3(1, 1, 0),
            new Vector3(-1, 1, 0),
        };

        IReadOnlyList<OverlayVertex> clipped = OverlayProjector.ProjectAndClip(overlay, face, new Vector3(0, 0, 1));

        Assert.Equal(4, clipped.Count);
        Assert.All(clipped, vertex => Assert.InRange(vertex.Position.Z, 0.009f, 0.011f));
        Assert.Contains(clipped, vertex => Math.Abs(vertex.UV.X - 0.25f) < 0.001f && Math.Abs(vertex.UV.Y - 0.25f) < 0.001f);
        Assert.Contains(clipped, vertex => Math.Abs(vertex.UV.X - 0.75f) < 0.001f && Math.Abs(vertex.UV.Y - 0.75f) < 0.001f);
    }

    [Fact]
    public void CompatibleNearbyTrianglesBatchByMaterialAndRenderOrder()
    {
        var triangles = new[]
        {
            OverlayTriangle.Create("decals/test", 1, new Vector3(0, 0, 0)),
            OverlayTriangle.Create("decals/test", 1, new Vector3(10, 10, 0)),
            OverlayTriangle.Create("decals/test", 2, new Vector3(10, 10, 0)),
        };

        IReadOnlyList<OverlayBatch> batches = OverlayBatcher.Batch(triangles);

        Assert.Equal(2, batches.Count);
        Assert.Equal(2, Assert.Single(batches, batch => batch.RenderOrder == 1).Triangles.Count);
    }

    private static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }
}
