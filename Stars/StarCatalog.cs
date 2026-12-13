using System.Numerics;
using System.Runtime.InteropServices;

namespace PmndrsSky.Stars;

[StructLayout(LayoutKind.Sequential)]
public struct StarInstanceData
{
    public Vector3 DirectionEq;
    public float Flux;
    public float Tone;
    public float TwinklePhase;
    public float TwinkleSpeed;
    public float Pad;
}

public static class StarCatalog
{
    // [RA hours, Dec degrees, visual magnitude, colour tone (0=warm K/M, 1=hot B/A)]
    private static readonly (float Ra, float Dec, float Mag, float Tone)[] BrightStars =
    [
        (6.7525f, -16.7161f, -1.46f, 0.92f), // Sirius
        (6.3992f, -52.6957f, -0.74f, 0.80f), // Canopus
        (14.2610f, 19.1824f, -0.05f, 0.12f), // Arcturus
        (18.6156f, 38.7837f,  0.03f, 0.82f), // Vega
        (5.2782f,  45.9980f,  0.08f, 0.35f), // Capella
        (5.2423f,  -8.2016f,  0.13f, 0.95f), // Rigel
        (7.6550f,   5.2250f,  0.34f, 0.50f), // Procyon
        (5.9195f,   7.4071f,  0.50f, 0.05f), // Betelgeuse
        (1.6286f, -57.2368f,  0.46f, 0.95f), // Achernar
        (19.8464f,  8.8683f,  0.77f, 0.88f), // Altair
        (4.5987f,  16.5093f,  0.85f, 0.10f), // Aldebaran
        (13.4199f, -11.1613f, 0.98f, 0.90f), // Spica
        (16.4901f, -26.4320f, 1.06f, 0.02f), // Antares
        (7.7553f,  28.0262f,  1.14f, 0.24f), // Pollux
        (22.9608f, -29.6222f, 1.16f, 0.78f), // Fomalhaut
        (20.6905f, 45.2803f,  1.25f, 0.72f), // Deneb
        (10.1395f, 11.9672f,  1.35f, 0.86f), // Regulus
        (7.5767f,  31.8883f,  1.58f, 0.72f), // Castor
        (11.0621f, 61.7508f,  1.79f, 0.28f), // Dubhe
        (11.0307f, 56.3824f,  2.37f, 0.75f), // Merak
        (11.8972f, 53.6948f,  2.41f, 0.70f), // Phecda
        (12.2571f, 57.0326f,  3.31f, 0.72f), // Megrez
        (12.9005f, 55.9598f,  1.77f, 0.88f), // Alioth
        (13.3987f, 54.9254f,  2.23f, 0.74f), // Mizar
        (13.7923f, 49.3133f,  1.86f, 0.88f), // Alkaid
        (0.1529f,  59.1498f,  2.27f, 0.66f), // Caph
        (0.6751f,  56.5373f,  2.24f, 0.18f), // Schedar
        (0.9451f,  60.7167f,  2.47f, 0.80f), // Gamma Cas
        (1.4303f,  60.2353f,  2.68f, 0.78f), // Ruchbah
        (1.9066f,  63.6700f,  3.35f, 0.85f), // Segin
        (2.5303f,  89.2641f,  1.98f, 0.48f), // Polaris
        (5.6036f,  -1.2019f,  1.69f, 0.95f), // Alnilam
        (5.6793f,  -1.9426f,  1.77f, 0.95f), // Alnitak
        (5.5334f,  -0.2991f,  2.23f, 0.95f), // Mintaka
    ];

    public static StarInstanceData[] Generate(int count = 9000, uint seed = 0x5eed, float limitingMagnitude = 6.5f)
    {
        uint s = seed;
        float Rand()
        {
            s = unchecked(s * 1664525u + 1013904223u);
            return s / 4294967296.0f;
        }

        uint ts = 0x9e3779b9u;
        float TwinkleRand()
        {
            ts = unchecked(ts * 1664525u + 1013904223u);
            return ts / 4294967296.0f;
        }

        int total = count + BrightStars.Length;
        var result = new StarInstanceData[total];

        for (int i = 0; i < count; i++)
        {
            float m = MathF.Max(1.0f, limitingMagnitude + 2.0f * MathF.Log10(MathF.Max(1e-6f, Rand())));
            float planeBias = Math.Clamp((m - 2.0f) / 4.5f, 0.0f, 1.0f) * 0.45f;
            Vector3 dir;
            if (Rand() < planeBias)
            {
                float l = Rand() * MathF.PI * 2.0f;
                float b = (Rand() + Rand() + Rand() + Rand() - 2.0f) * 0.16f;
                dir = Celestial.GalacticToEquatorial(l, b);
            }
            else
            {
                float y = Rand() * 2.0f - 1.0f;
                float r = MathF.Sqrt(MathF.Max(0.0f, 1.0f - y * y));
                float a = Rand() * MathF.PI * 2.0f;
                dir = new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r);
            }

            result[i] = new StarInstanceData
            {
                DirectionEq = Vector3.Normalize(dir),
                Flux = MathF.Pow(10.0f, -0.4f * m),
                Tone = Rand(),
                TwinklePhase = TwinkleRand() * MathF.PI * 2.0f,
                TwinkleSpeed = 1.5f + TwinkleRand() * 2.5f
            };
        }

        for (int j = 0; j < BrightStars.Length; j++)
        {
            var (ra, dec, mag, tone) = BrightStars[j];
            result[count + j] = new StarInstanceData
            {
                DirectionEq = Celestial.EquatorialDirection(ra, dec),
                Flux = MathF.Pow(10.0f, -0.4f * mag),
                Tone = tone,
                TwinklePhase = TwinkleRand() * MathF.PI * 2.0f,
                TwinkleSpeed = 1.5f + TwinkleRand() * 2.5f
            };
        }

        return result;
    }
}
