using System;
using System.Drawing;

namespace Source2Roblox.Textures
{
    public static class NormalMapConverter
    {
        public static Bitmap FromVtf(Image source, VTFFlags flags)
        {
            if ((flags & VTFFlags.SSBump) != 0)
                return SSBump.ToNormalMap(source);

            if ((flags & VTFFlags.Normal) != 0)
                return ToRobloxTangent(source);

            return null;
        }

        public static Bitmap ToRobloxTangent(Image source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));

            var input = source as Bitmap ?? new Bitmap(source);
            var output = new Bitmap(input.Width, input.Height);

            for (int y = 0; y < input.Height; y++)
            {
                for (int x = 0; x < input.Width; x++)
                {
                    Color pixel = input.GetPixel(x, y);
                    float nx = Unpack(pixel.R);
                    float ny = -Unpack(pixel.G);
                    float nz = Unpack(pixel.B);
                    float length = (float)Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));

                    if (!float.IsFinite(length) || length < 0.0001f)
                    {
                        output.SetPixel(x, y, Color.FromArgb(255, 127, 127, 255));
                        continue;
                    }

                    output.SetPixel(
                        x,
                        y,
                        Color.FromArgb(255, Pack(nx / length), Pack(ny / length), Pack(nz / length))
                    );
                }
            }

            if (!ReferenceEquals(input, source))
                input.Dispose();

            return output;
        }

        private static float Unpack(byte value) => (value - 127.5f) / 127.5f;

        private static byte Pack(float value)
        {
            float clamped = Math.Max(-1f, Math.Min(1f, value));
            return (byte)Math.Round((clamped * 127.5f) + 127.5f);
        }
    }
}
