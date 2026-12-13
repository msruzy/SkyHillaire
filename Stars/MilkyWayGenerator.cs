namespace PmndrsSky.Stars;

/// <summary>
/// Procedural equirectangular Milky Way glow + Great Rift dust map in galactic coordinates.
/// Ported from pmndrs/sky/src/sky/stars/milkyWay.ts.
/// </summary>
public static class MilkyWayGenerator
{
    private const float Deg = MathF.PI / 180.0f;

    private static float Hash3(int x, int y, int z)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + z * 2147483647;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            return ((uint)(h ^ (int)((uint)h >> 16))) / 4294967296.0f;
        }
    }

    private static float ValueNoise3(float x, float y, float z)
    {
        int xi = (int)MathF.Floor(x);
        int yi = (int)MathF.Floor(y);
        int zi = (int)MathF.Floor(z);
        float xf = x - xi;
        float yf = y - yi;
        float zf = z - zi;
        float u = xf * xf * (3.0f - 2.0f * xf);
        float v = yf * yf * (3.0f - 2.0f * yf);
        float w = zf * zf * (3.0f - 2.0f * zf);

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
        float C(int dx, int dy, int dz) => Hash3(xi + dx, yi + dy, zi + dz);

        return Lerp(
            Lerp(Lerp(C(0, 0, 0), C(1, 0, 0), u), Lerp(C(0, 1, 0), C(1, 1, 0), u), v),
            Lerp(Lerp(C(0, 0, 1), C(1, 0, 1), u), Lerp(C(0, 1, 1), C(1, 1, 1), u), v),
            w);
    }

    private static float Fbm3(float x, float y, float z, int octaves)
    {
        float sum = 0.0f;
        float amp = 0.5f;
        float norm = 0.0f;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * ValueNoise3(x, y, z);
            norm += amp;
            x *= 2.03f;
            y *= 2.03f;
            z *= 2.03f;
            amp *= 0.5f;
        }
        return sum / norm;
    }

    public static ushort[] GenerateRgba16F(int width = 1024, int height = 512)
    {
        var data = new ushort[width * height * 4];
        ushort oneHalf = BitConverter.HalfToUInt16Bits((Half)1.0f);

        Parallel.For(0, height, j =>
        {
            float b = ((j + 0.5f) / height - 0.5f) * MathF.PI;
            float bDeg = b / Deg;
            float cb = MathF.Cos(b);
            float y = MathF.Sin(b);

            for (int i = 0; i < width; i++)
            {
                float l = ((i + 0.5f) / width - 0.5f) * MathF.PI * 2.0f;
                float lDeg = l / Deg;
                float x = cb * MathF.Cos(l);
                float z = cb * MathF.Sin(l);

                float inward = MathF.Exp(-MathF.Pow(lDeg / 70.0f, 2.0f));
                float disk = MathF.Exp(-MathF.Abs(bDeg) / (3.5f + 3.5f * inward)) * (0.3f + 0.7f * inward);
                float bulge = 1.1f * MathF.Exp(-(MathF.Pow(lDeg / 13.0f, 2.0f) + MathF.Pow(bDeg / 9.0f, 2.0f)));
                float mottle = 0.45f + 1.1f * Fbm3(x * 9.0f + 11.0f, y * 9.0f, z * 9.0f, 4);
                float clumps = Fbm3(x * 26.0f, y * 26.0f + 7.0f, z * 26.0f, 3);

                float lane = Fbm3(x * 14.0f + 3.0f, y * 14.0f, z * 14.0f - 5.0f, 4);
                float riftCentre = 1.2f + 2.5f * MathF.Sin(lDeg * 0.05f);
                float riftWindow = (lDeg > -15.0f && lDeg < 75.0f) ? MathF.Exp(-MathF.Pow((lDeg - 30.0f) / 35.0f, 2.0f)) : 0.0f;
                float dust =
                    1.3f * MathF.Exp(-MathF.Pow(bDeg / 1.6f, 2.0f)) * lane +
                    2.2f * riftWindow * MathF.Exp(-MathF.Pow((bDeg - riftCentre) / 2.2f, 2.0f)) * (0.4f + lane);

                float glow = (disk * mottle * (0.75f + 0.5f * clumps) + bulge * (0.8f + 0.4f * clumps)) * 0.6f;
                float warm = MathF.Min(1.0f, bulge / (disk * 0.6f + bulge + 1e-4f));

                float r = glow * (0.78f + 0.22f * warm) * MathF.Exp(-dust * 0.9f);
                float g = glow * (0.82f + 0.02f * warm) * MathF.Exp(-dust * 1.15f);
                float bl = glow * (1.0f - 0.3f * warm) * MathF.Exp(-dust * 1.5f);

                int idx = (j * width + i) * 4;
                data[idx + 0] = BitConverter.HalfToUInt16Bits((Half)r);
                data[idx + 1] = BitConverter.HalfToUInt16Bits((Half)g);
                data[idx + 2] = BitConverter.HalfToUInt16Bits((Half)bl);
                data[idx + 3] = oneHalf;
            }
        });

        return data;
    }
}
