using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RobloxFiles.DataTypes;

namespace Source2Roblox.World.Types
{
    public sealed class Overlay
    {
        public const int RecordSize = 352;
        public const int MaxFaces = 64;

        public int Id { get; }
        public ushort TextureInfo { get; }
        public int RenderOrder { get; }
        public IReadOnlyList<int> FaceIndices { get; }
        public float UMin { get; }
        public float UMax { get; }
        public float VMin { get; }
        public float VMax { get; }
        public IReadOnlyList<Vector3> UVPoints { get; }
        public Vector3 Origin { get; }
        public Vector3 BasisNormal { get; }

        public Overlay(BinaryReader reader)
        {
            Id = reader.ReadInt32();
            TextureInfo = reader.ReadUInt16();
            ushort packed = reader.ReadUInt16();
            int faceCount = packed & 0x3FFF;
            RenderOrder = packed >> 14;

            if (faceCount > MaxFaces)
                throw new InvalidDataException($"Overlay {Id} declares {faceCount} faces; maximum is {MaxFaces}.");

            var allFaces = new int[MaxFaces];
            for (int i = 0; i < allFaces.Length; i++)
                allFaces[i] = reader.ReadInt32();
            FaceIndices = allFaces.Take(faceCount).ToArray();

            UMin = reader.ReadSingle();
            UMax = reader.ReadSingle();
            VMin = reader.ReadSingle();
            VMax = reader.ReadSingle();

            var points = new Vector3[4];
            for (int i = 0; i < points.Length; i++)
                points[i] = reader.ReadVector3();
            UVPoints = points;

            Origin = reader.ReadVector3();
            BasisNormal = reader.ReadVector3();
        }

        private Overlay(Vector3[] points, Vector3 basisNormal, float uMin, float uMax, float vMin, float vMax)
        {
            UVPoints = points;
            BasisNormal = basisNormal;
            UMin = uMin;
            UMax = uMax;
            VMin = vMin;
            VMax = vMax;
            FaceIndices = Array.Empty<int>();
            Origin = new Vector3();
        }

        public static Overlay CreateForTesting(
            Vector3[] points,
            Vector3 basisNormal,
            float uMin,
            float uMax,
            float vMin,
            float vMax)
        {
            if (points == null || points.Length != 4)
                throw new ArgumentException("An overlay requires four UV points.", nameof(points));

            return new Overlay(points, basisNormal, uMin, uMax, vMin, vMax);
        }
    }

    public sealed class OverlayVertex
    {
        public Vector3 Position { get; }
        public Vector2 UV { get; }
        public Vector3 Normal { get; }
        public byte Alpha { get; }

        public OverlayVertex(Vector3 position, Vector2 uv, byte alpha = 255, Vector3 normal = null)
        {
            Position = position;
            UV = uv;
            Alpha = alpha;
            Normal = normal ?? new Vector3(0, 0, 1);
        }

        public OverlayVertex Lerp(OverlayVertex other, float t)
        {
            return new OverlayVertex(
                Position.Lerp(other.Position, t),
                UV.Lerp(other.UV, t),
                (byte)Math.Round(Alpha + ((other.Alpha - Alpha) * t)),
                Normal.Lerp(other.Normal, t).Unit);
        }
    }

    public static class OverlayProjector
    {
        private const float ProjectionEpsilon = 0.00001f;
        private const float SurfaceOffset = 0.01f;

        public static IReadOnlyList<OverlayVertex> ProjectAndClip(
            Overlay overlay,
            IReadOnlyList<Vector3> facePolygon,
            Vector3 faceNormal)
        {
            if (facePolygon == null || facePolygon.Count < 3)
                return Array.Empty<OverlayVertex>();

            faceNormal = faceNormal.Unit;
            float denominator = overlay.BasisNormal.Dot(faceNormal);
            if (Math.Abs(denominator) < ProjectionEpsilon)
                return Array.Empty<OverlayVertex>();

            Vector2[] uvs =
            {
                new Vector2(overlay.UMin, overlay.VMin),
                new Vector2(overlay.UMin, overlay.VMax),
                new Vector2(overlay.UMax, overlay.VMax),
                new Vector2(overlay.UMax, overlay.VMin),
            };

            var polygon = new List<OverlayVertex>(4);
            Vector3 planePoint = facePolygon[0];
            for (int i = 0; i < 4; i++)
            {
                Vector3 point = overlay.Origin + overlay.UVPoints[i];
                float distance = (planePoint - point).Dot(faceNormal) / denominator;
                float orderedOffset = SurfaceOffset * (1f + (overlay.RenderOrder * 0.5f));
                Vector3 projected = point + (overlay.BasisNormal * distance) + (faceNormal * orderedOffset);
                polygon.Add(new OverlayVertex(projected, uvs[i], 255, faceNormal));
            }

            Vector3 polygonNormal = new Vector3();
            for (int i = 0; i < facePolygon.Count; i++)
                polygonNormal += facePolygon[i].Cross(facePolygon[(i + 1) % facePolygon.Count]);
            float orientation = polygonNormal.Dot(faceNormal) < 0 ? -1f : 1f;

            for (int edgeIndex = 0; edgeIndex < facePolygon.Count && polygon.Count > 0; edgeIndex++)
            {
                Vector3 edgeStart = facePolygon[edgeIndex];
                Vector3 edgeEnd = facePolygon[(edgeIndex + 1) % facePolygon.Count];
                Vector3 edge = edgeEnd - edgeStart;
                var input = polygon;
                polygon = new List<OverlayVertex>();

                OverlayVertex previous = input[input.Count - 1];
                float previousDistance = edge.Cross(previous.Position - edgeStart).Dot(faceNormal) * orientation;

                foreach (OverlayVertex current in input)
                {
                    float currentDistance = edge.Cross(current.Position - edgeStart).Dot(faceNormal) * orientation;
                    bool currentInside = currentDistance >= -ProjectionEpsilon;
                    bool previousInside = previousDistance >= -ProjectionEpsilon;

                    if (currentInside != previousInside)
                    {
                        float t = previousDistance / (previousDistance - currentDistance);
                        polygon.Add(previous.Lerp(current, t));
                    }

                    if (currentInside)
                        polygon.Add(current);

                    previous = current;
                    previousDistance = currentDistance;
                }
            }

            return polygon;
        }
    }

    public sealed class OverlayTriangle
    {
        public string Material { get; }
        public int RenderOrder { get; }
        public IReadOnlyList<OverlayVertex> Vertices { get; }
        public Vector3 Center { get; }

        public OverlayTriangle(string material, int renderOrder, params OverlayVertex[] vertices)
        {
            if (vertices == null || vertices.Length != 3)
                throw new ArgumentException("An overlay triangle requires three vertices.", nameof(vertices));

            Material = material;
            RenderOrder = renderOrder;
            Vertices = vertices;
            Center = (vertices[0].Position + vertices[1].Position + vertices[2].Position) / 3f;
        }

        public static OverlayTriangle Create(string material, int renderOrder, Vector3 center)
        {
            return new OverlayTriangle(
                material,
                renderOrder,
                new OverlayVertex(center, new Vector2()),
                new OverlayVertex(center + new Vector3(1, 0, 0), new Vector2(1, 0)),
                new OverlayVertex(center + new Vector3(0, 1, 0), new Vector2(0, 1)));
        }
    }

    public sealed class OverlayBatch
    {
        public string Material { get; }
        public int RenderOrder { get; }
        public IReadOnlyList<OverlayTriangle> Triangles { get; }

        public OverlayBatch(string material, int renderOrder, IReadOnlyList<OverlayTriangle> triangles)
        {
            Material = material;
            RenderOrder = renderOrder;
            Triangles = triangles;
        }
    }

    public static class OverlayBatcher
    {
        private const float CellSize = 4096f;

        public static IReadOnlyList<OverlayBatch> Batch(IEnumerable<OverlayTriangle> triangles)
        {
            return triangles
                .GroupBy(triangle => new
                {
                    Material = triangle.Material.ToLowerInvariant(),
                    triangle.RenderOrder,
                    X = (int)Math.Floor(triangle.Center.X / CellSize),
                    Y = (int)Math.Floor(triangle.Center.Y / CellSize),
                    Z = (int)Math.Floor(triangle.Center.Z / CellSize),
                })
                .Select(group => new OverlayBatch(group.Key.Material, group.Key.RenderOrder, group.ToList()))
                .OrderBy(batch => batch.RenderOrder)
                .ThenBy(batch => batch.Material)
                .ToList();
        }
    }
}
