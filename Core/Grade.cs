using System.Globalization;
using System.Numerics;

namespace PmndrsSky.Core;

public enum GradeEase { Linear, Smooth }

public enum GradeZoneName { Zenith, Horizon, Sunward, Antisun, Glow, Ground }

public sealed class GradeZone
{
    public Vector3 Color { get; set; } = Vector3.One;
    public float Amount { get; set; } = 0.0f;
    public float Brightness { get; set; } = 0.0f;

    public GradeZone Clone() => new() { Color = Color, Amount = Amount, Brightness = Brightness };
}

public sealed class GradeShape
{
    public float HorizonHeight { get; set; } = 30.0f;
    public float SunwardWidth { get; set; } = 70.0f;
    public float AntisunWidth { get; set; } = 60.0f;
    public float GlowSize { get; set; } = 25.0f;

    public GradeShape Clone() => new()
    {
        HorizonHeight = HorizonHeight,
        SunwardWidth = SunwardWidth,
        AntisunWidth = AntisunWidth,
        GlowSize = GlowSize
    };
}

public sealed class GradeFill
{
    public Vector3 Zenith { get; set; } = SkyGrade.HexToLinear("#0a1530");
    public Vector3 Horizon { get; set; } = SkyGrade.HexToLinear("#1d2c52");
    public float Intensity { get; set; } = 0.0f;

    public GradeFill Clone() => new() { Zenith = Zenith, Horizon = Horizon, Intensity = Intensity };
}

public sealed class GradeAmbient
{
    public Vector3 Color { get; set; } = SkyGrade.HexToLinear("#7088c0");
    public Vector3 GroundColor { get; set; } = SkyGrade.HexToLinear("#10141f");
    public float Intensity { get; set; } = 0.0f;

    public GradeAmbient Clone() => new() { Color = Color, GroundColor = GroundColor, Intensity = Intensity };
}

public sealed class GradeGradientStop
{
    public float At { get; set; }
    public Vector3 Color { get; set; } = Vector3.One;
    public GradeEase Ease { get; set; } = GradeEase.Linear;
}

public sealed class GradeGradient
{
    public List<GradeGradientStop> Stops { get; set; } = [];
    public float Amount { get; set; } = 1.0f;
    public float Replace { get; set; } = 0.0f;
}

public sealed class SkyGradeKey
{
    public float Elevation { get; set; }
    public GradeEase Ease { get; set; } = GradeEase.Linear;
    public float Exposure { get; set; } = 0.0f;
    public float Saturation { get; set; } = 1.0f;
    public float Temperature { get; set; } = 0.0f;
    public float Tint { get; set; } = 0.0f;
    public float Hue { get; set; } = 0.0f;
    public GradeShape Shape { get; set; } = new();
    public Dictionary<GradeZoneName, GradeZone> Zones { get; set; } = new()
    {
        [GradeZoneName.Zenith] = new(),
        [GradeZoneName.Horizon] = new(),
        [GradeZoneName.Sunward] = new(),
        [GradeZoneName.Antisun] = new(),
        [GradeZoneName.Glow] = new(),
        [GradeZoneName.Ground] = new(),
    };
    public GradeFill Fill { get; set; } = new();
    public GradeGradient? Gradient { get; set; }
    public GradeAmbient? Ambient { get; set; }
}

public readonly record struct SkyGradeEvaluation(
    int Index,
    float Fraction,
    float W,
    float[] Matrix3x3RowMajor,
    GradeAmbient? Ambient);

public sealed class SkyGradeBake
{
    public ushort[] ColorizeRgba16F { get; }
    public ushort[] FillGainRgba16F { get; }
    public int KeyCount { get; set; }

    public SkyGradeBake()
    {
        int size = SkyGrade.MaxGradeKeys * SkyGrade.ElevationRes * SkyGrade.AzimuthRes * 4;
        ColorizeRgba16F = new ushort[size];
        FillGainRgba16F = new ushort[size];
    }
}

/// <summary>
/// Full C# port of pmndrs/sky/src/grade.ts: authored time-of-day keyframe color grading
/// baked into 32x64x16 3D lookup tables.
/// </summary>
public sealed class SkyGrade
{
    public const int MaxGradeKeys = 16;
    public const int AzimuthRes = 32;
    public const int ElevationRes = 64;
    private const float GroundBlendDeg = 3.0f;
    private static readonly float[] Lum = [0.2126f, 0.7152f, 0.0722f];

    public string Name { get; set; }
    public List<SkyGradeKey> Keys { get; } = [];

    private readonly List<float[]> _matrices = [];
    public event Action? Changed;

    public SkyGrade(string name, IEnumerable<SkyGradeKey> keys)
    {
        Name = name;
        SetKeys(keys);
    }

    public void SetKeys(IEnumerable<SkyGradeKey> keys)
    {
        Keys.Clear();
        Keys.AddRange(keys.OrderBy(k => k.Elevation).Take(MaxGradeKeys));
        RebuildMatrices();
        Changed?.Invoke();
    }

    public void NotifyChanged()
    {
        Keys.Sort((a, b) => a.Elevation.CompareTo(b.Elevation));
        RebuildMatrices();
        Changed?.Invoke();
    }

    private void RebuildMatrices()
    {
        _matrices.Clear();
        foreach (var k in Keys)
            _matrices.Add(ComputeKeyMatrix(k));
    }

    public bool HasAmbient => Keys.Any(k => k.Ambient != null);

    public SkyGradeEvaluation Evaluate(float sunElevationDeg)
    {
        int n = Keys.Count;
        if (n == 0)
        {
            return new SkyGradeEvaluation(0, 0.0f, 0.5f / MaxGradeKeys, [1, 0, 0, 0, 1, 0, 0, 0, 1], null);
        }

        var (index, fraction) = Segment(sunElevationDeg);
        int next = Math.Min(index + 1, n - 1);

        var ma = _matrices[index];
        var mb = _matrices[next];
        var mat = new float[9];
        for (int i = 0; i < 9; i++)
            mat[i] = ma[i] + (mb[i] - ma[i]) * fraction;

        GradeAmbient? ambient = LerpAmbient(Keys[index].Ambient, Keys[next].Ambient, fraction);
        if (ambient == null)
        {
            var lit = Keys.FirstOrDefault(k => k.Ambient != null)?.Ambient;
            if (lit != null)
                ambient = new GradeAmbient { Color = lit.Color, GroundColor = lit.GroundColor, Intensity = 0.0f };
        }

        float w = (index + fraction + 0.5f) / MaxGradeKeys;
        return new SkyGradeEvaluation(index, fraction, w, mat, ambient);
    }

    public void Bake(SkyGradeBake target)
    {
        for (int k = 0; k < MaxGradeKeys; k++)
        {
            SkyGradeKey? key = k < Keys.Count ? Keys[k] : null;
            for (int j = 0; j < ElevationRes; j++)
            {
                float elev = RowElevation(j);
                for (int i = 0; i < AzimuthRes; i++)
                {
                    float az = ColumnAzimuth(i);
                    int o = ((k * ElevationRes + j) * AzimuthRes + i) * 4;
                    if (key == null)
                    {
                        target.ColorizeRgba16F[o + 0] = 0;
                        target.ColorizeRgba16F[o + 1] = 0;
                        target.ColorizeRgba16F[o + 2] = 0;
                        target.ColorizeRgba16F[o + 3] = 0;
                        target.FillGainRgba16F[o + 0] = 0;
                        target.FillGainRgba16F[o + 1] = 0;
                        target.FillGainRgba16F[o + 2] = 0;
                        target.FillGainRgba16F[o + 3] = BitConverter.HalfToUInt16Bits((Half)1.0f);
                        continue;
                    }

                    EvaluateTexel(key, elev, az, out Vector3 colorize, out float amount, out Vector3 fill, out float gain);
                    target.ColorizeRgba16F[o + 0] = BitConverter.HalfToUInt16Bits((Half)colorize.X);
                    target.ColorizeRgba16F[o + 1] = BitConverter.HalfToUInt16Bits((Half)colorize.Y);
                    target.ColorizeRgba16F[o + 2] = BitConverter.HalfToUInt16Bits((Half)colorize.Z);
                    target.ColorizeRgba16F[o + 3] = BitConverter.HalfToUInt16Bits((Half)amount);
                    target.FillGainRgba16F[o + 0] = BitConverter.HalfToUInt16Bits((Half)fill.X);
                    target.FillGainRgba16F[o + 1] = BitConverter.HalfToUInt16Bits((Half)fill.Y);
                    target.FillGainRgba16F[o + 2] = BitConverter.HalfToUInt16Bits((Half)fill.Z);
                    target.FillGainRgba16F[o + 3] = BitConverter.HalfToUInt16Bits((Half)gain);
                }
            }
        }
        target.KeyCount = Keys.Count;
    }

    private (int Index, float Fraction) Segment(float elevation)
    {
        int n = Keys.Count;
        if (n <= 1 || elevation <= Keys[0].Elevation)
            return (0, 0.0f);
        if (elevation >= Keys[n - 1].Elevation)
            return (n - 1, 0.0f);

        for (int i = 1; i < n; i++)
        {
            if (elevation <= Keys[i].Elevation)
            {
                float span = Keys[i].Elevation - Keys[i - 1].Elevation;
                float t = span <= 0.0f ? 1.0f : (elevation - Keys[i - 1].Elevation) / span;
                if (Keys[i].Ease == GradeEase.Smooth)
                    t = t * t * (3.0f - 2.0f * t);
                return (i - 1, Math.Clamp(t, 0.0f, 1.0f));
            }
        }
        return (n - 1, 0.0f);
    }

    private static GradeAmbient? LerpAmbient(GradeAmbient? a, GradeAmbient? b, float t)
    {
        if (a == null && b == null) return null;
        if (a == null) return new GradeAmbient { Color = b!.Color, GroundColor = b.GroundColor, Intensity = b.Intensity * t };
        if (b == null) return new GradeAmbient { Color = a.Color, GroundColor = a.GroundColor, Intensity = a.Intensity * (1.0f - t) };
        return new GradeAmbient
        {
            Color = Vector3.Lerp(a.Color, b.Color, t),
            GroundColor = Vector3.Lerp(a.GroundColor, b.GroundColor, t),
            Intensity = a.Intensity + (b.Intensity - a.Intensity) * t
        };
    }

    public static float RowElevation(int j)
    {
        float s = ((float)j / (ElevationRes - 1)) * 2.0f - 1.0f;
        return MathF.Sign(s) * s * s * 90.0f;
    }

    public static float ColumnAzimuth(int i) => ((float)i / (AzimuthRes - 1)) * 180.0f;

    private static float Smoothstep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0.0f, 1.0f);
        return t * t * (3.0f - 2.0f * t);
    }

    private static Vector3 NormalizedTarget(Vector3 c)
    {
        float avg = (c.X + c.Y + c.Z) / 3.0f;
        return avg < 1e-5f ? Vector3.One : c / avg;
    }

    private static void EvaluateTexel(
        SkyGradeKey key,
        float viewElevationDeg,
        float azimuthDeg,
        out Vector3 colorize,
        out float amount,
        out Vector3 fill,
        out float gain)
    {
        var shape = key.Shape;
        float e = viewElevationDeg;
        float az = Math.Clamp(MathF.Abs(azimuthDeg), 0.0f, 180.0f);

        float wz = Smoothstep(0.0f, shape.HorizonHeight, e);
        float band = 1.0f - wz;

        float er = e * (MathF.PI / 180.0f);
        float sr = key.Elevation * (MathF.PI / 180.0f);
        float cosGamma = MathF.Sin(er) * MathF.Sin(sr) + MathF.Cos(er) * MathF.Cos(sr) * MathF.Cos(az * (MathF.PI / 180.0f));
        float gamma = MathF.Acos(Math.Clamp(cosGamma, -1.0f, 1.0f)) * (180.0f / MathF.PI);

        float wSun = Smoothstep(shape.SunwardWidth, 0.0f, az) * band;
        float wAnti = Smoothstep(180.0f - shape.AntisunWidth, 180.0f, az) * band;
        float wGlow = Smoothstep(shape.GlowSize, 0.0f, gamma);
        float wGround = e < 0.0f ? Smoothstep(0.0f, -GroundBlendDeg, e) : 0.0f;

        var zh = key.Zones[GradeZoneName.Horizon];
        var zz = key.Zones[GradeZoneName.Zenith];
        Vector3 nh = NormalizedTarget(zh.Color);
        Vector3 nz = NormalizedTarget(zz.Color);

        Vector3 p = Vector3.Lerp(nh * zh.Amount, nz * zz.Amount, wz);
        float a = zh.Amount + (zz.Amount - zh.Amount) * wz;
        float ev = zh.Brightness + (zz.Brightness - zh.Brightness) * wz;

        Vector3 gradRgb = Vector3.Zero;
        float replace = 0.0f;
        if (key.Gradient != null && key.Gradient.Stops.Count > 0)
        {
            gradRgb = SampleGradient(key.Gradient.Stops, e);
            float alpha = key.Gradient.Amount;
            if (alpha > 0.0f)
            {
                Vector3 n = NormalizedTarget(gradRgb);
                p = p * (1.0f - alpha) + n * alpha;
                a = a * (1.0f - alpha) + alpha;
            }
            replace = key.Gradient.Replace;
        }

        void Over(GradeZone zone, float mask)
        {
            if (mask <= 0.0f) return;
            float alpha = mask * zone.Amount;
            if (alpha > 0.0f)
            {
                Vector3 n = NormalizedTarget(zone.Color);
                p = p * (1.0f - alpha) + n * alpha;
                a = a * (1.0f - alpha) + alpha;
            }
            ev += mask * zone.Brightness;
        }

        Over(key.Zones[GradeZoneName.Sunward], wSun);
        Over(key.Zones[GradeZoneName.Antisun], wAnti);
        Over(key.Zones[GradeZoneName.Glow], wGlow);
        Over(key.Zones[GradeZoneName.Ground], wGround);

        colorize = p;
        amount = a;
        float rawGain = MathF.Pow(2.0f, ev);
        gain = rawGain * (1.0f - replace);

        float rg = replace * rawGain;
        fill = Vector3.Lerp(key.Fill.Horizon, key.Fill.Zenith, wz) * key.Fill.Intensity +
               (key.Gradient != null ? gradRgb * rg : Vector3.Zero);
    }

    private static Vector3 SampleGradient(List<GradeGradientStop> stops, float elevationDeg)
    {
        if (elevationDeg <= stops[0].At) return stops[0].Color;
        if (elevationDeg >= stops[^1].At) return stops[^1].Color;

        for (int i = 1; i < stops.Count; i++)
        {
            var b = stops[i];
            if (elevationDeg > b.At) continue;
            var a = stops[i - 1];
            float span = b.At - a.At;
            float raw = span <= 0.0f ? 1.0f : (elevationDeg - a.At) / span;
            float t = b.Ease == GradeEase.Smooth ? raw * raw * (3.0f - 2.0f * raw) : raw;
            return Vector3.Lerp(a.Color, b.Color, t);
        }
        return stops[^1].Color;
    }

    private static float[] ComputeKeyMatrix(SkyGradeKey key)
    {
        float wr = 1.0f + 0.3f * key.Temperature;
        float wg = 1.0f - 0.3f * key.Tint;
        float wb = 1.0f - 0.3f * key.Temperature;
        float wl = Lum[0] * wr + Lum[1] * wg + Lum[2] * wb;
        float[] balance = [wr / wl, 0, 0, 0, wg / wl, 0, 0, 0, wb / wl];

        float h = key.Hue * (MathF.PI / 180.0f);
        float c = MathF.Cos(h);
        float s = MathF.Sin(h);
        float lr = Lum[0], lg = Lum[1], lb = Lum[2];
        float[] hue =
        [
            lr + c * (1 - lr) - s * lr, lg - c * lg - s * lg, lb - c * lb + s * (1 - lb),
            lr - c * lr + s * 0.143f,   lg + c * (1 - lg) + s * 0.14f, lb - c * lb - s * 0.283f,
            lr - c * lr - s * (1 - lr), lg - c * lg + s * lg, lb + c * (1 - lb) + s * lb
        ];

        float k = key.Saturation;
        float[] sat =
        [
            lr + k * (1 - lr), lg - k * lg, lb - k * lb,
            lr - k * lr, lg + k * (1 - lg), lb - k * lb,
            lr - k * lr, lg - k * lg, lb + k * (1 - lb)
        ];

        float[] Mul3(float[] a, float[] b)
        {
            var o = new float[9];
            for (int r = 0; r < 3; r++)
                for (int col = 0; col < 3; col++)
                    o[r * 3 + col] = a[r * 3] * b[col] + a[r * 3 + 1] * b[3 + col] + a[r * 3 + 2] * b[6 + col];
            return o;
        }

        float e = MathF.Pow(2.0f, key.Exposure);
        var m = Mul3(sat, Mul3(hue, balance));
        for (int i = 0; i < 9; i++) m[i] *= e;
        return m;
    }

    public static Vector3 HexToLinear(string hex)
    {
        hex = hex.TrimStart('#');
        int r = int.Parse(hex.AsSpan(0, 2), NumberStyles.HexNumber);
        int g = int.Parse(hex.AsSpan(2, 2), NumberStyles.HexNumber);
        int b = int.Parse(hex.AsSpan(4, 2), NumberStyles.HexNumber);
        static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        return new Vector3(SrgbToLinear(r / 255.0f), SrgbToLinear(g / 255.0f), SrgbToLinear(b / 255.0f));
    }

    public static SkyGrade CreateBlueNight() => new("blue-night",
    [
        new SkyGradeKey
        {
            Elevation = -18.0f,
            Fill = new GradeFill { Zenith = HexToLinear("#0b1836"), Horizon = HexToLinear("#1e2f58"), Intensity = 0.9f },
            Ambient = new GradeAmbient { Color = HexToLinear("#7088c0"), GroundColor = HexToLinear("#121a2c"), Intensity = 1.0f }
        },
        new SkyGradeKey
        {
            Elevation = -8.0f,
            Fill = new GradeFill { Zenith = HexToLinear("#0b1836"), Horizon = HexToLinear("#26386a"), Intensity = 0.45f },
            Ambient = new GradeAmbient { Color = HexToLinear("#7890c4"), GroundColor = HexToLinear("#141c2e"), Intensity = 0.6f }
        },
        new SkyGradeKey
        {
            Elevation = 2.0f,
            Ambient = new GradeAmbient { Color = HexToLinear("#8aa0d0"), GroundColor = HexToLinear("#1a1e28"), Intensity = 0.0f }
        }
    ]);

    public static SkyGrade CreateStorybook()
    {
        var k1 = new SkyGradeKey
        {
            Elevation = -18.0f,
            Saturation = 0.9f,
            Fill = new GradeFill { Zenith = HexToLinear("#0d1a3d"), Horizon = HexToLinear("#24346a"), Intensity = 1.0f },
            Ambient = new GradeAmbient { Color = HexToLinear("#6c84c4"), GroundColor = HexToLinear("#131b30"), Intensity = 1.0f }
        };
        k1.Zones[GradeZoneName.Zenith] = new GradeZone { Color = HexToLinear("#2a3f8f"), Amount = 0.6f };
        k1.Zones[GradeZoneName.Horizon] = new GradeZone { Color = HexToLinear("#4a5aa8"), Amount = 0.5f };

        var k2 = new SkyGradeKey
        {
            Elevation = -7.0f,
            Ease = GradeEase.Smooth,
            Fill = new GradeFill { Zenith = HexToLinear("#101d44"), Horizon = HexToLinear("#2a3570"), Intensity = 0.55f },
            Ambient = new GradeAmbient { Color = HexToLinear("#7a86c4"), GroundColor = HexToLinear("#18192c"), Intensity = 0.6f }
        };
        k2.Zones[GradeZoneName.Zenith] = new GradeZone { Color = HexToLinear("#3d4fa8"), Amount = 0.55f };
        k2.Zones[GradeZoneName.Horizon] = new GradeZone { Color = HexToLinear("#8a78c8"), Amount = 0.5f };
        k2.Zones[GradeZoneName.Sunward] = new GradeZone { Color = HexToLinear("#e89a7a"), Amount = 0.55f, Brightness = 0.3f };
        k2.Zones[GradeZoneName.Antisun] = new GradeZone { Color = HexToLinear("#7a6ab0"), Amount = 0.4f };

        var k3 = new SkyGradeKey
        {
            Elevation = 0.0f,
            Shape = new GradeShape { HorizonHeight = 25, SunwardWidth = 80, AntisunWidth = 70, GlowSize = 22 },
            Ambient = new GradeAmbient { Color = HexToLinear("#8a86c0"), GroundColor = HexToLinear("#20182a"), Intensity = 0.15f }
        };
        k3.Zones[GradeZoneName.Zenith] = new GradeZone { Color = HexToLinear("#6a8fd8"), Amount = 0.45f };
        k3.Zones[GradeZoneName.Horizon] = new GradeZone { Color = HexToLinear("#f2b98f"), Amount = 0.35f };
        k3.Zones[GradeZoneName.Sunward] = new GradeZone { Color = HexToLinear("#ff9e6e"), Amount = 0.55f, Brightness = 0.2f };
        k3.Zones[GradeZoneName.Antisun] = new GradeZone { Color = HexToLinear("#e9a3c9"), Amount = 0.6f, Brightness = 0.15f };
        k3.Zones[GradeZoneName.Glow] = new GradeZone { Color = HexToLinear("#ffd59a"), Amount = 0.5f };

        var k4 = new SkyGradeKey
        {
            Elevation = 8.0f,
            Ease = GradeEase.Smooth,
            Shape = new GradeShape { HorizonHeight = 30, GlowSize = 25 },
            Ambient = new GradeAmbient { Color = Vector3.One, GroundColor = HexToLinear("#404040"), Intensity = 0.0f }
        };
        k4.Zones[GradeZoneName.Zenith] = new GradeZone { Color = HexToLinear("#5d8fdc"), Amount = 0.4f };
        k4.Zones[GradeZoneName.Horizon] = new GradeZone { Color = HexToLinear("#f3d2a8"), Amount = 0.35f };
        k4.Zones[GradeZoneName.Sunward] = new GradeZone { Color = HexToLinear("#ffc58a"), Amount = 0.45f };
        k4.Zones[GradeZoneName.Antisun] = new GradeZone { Color = HexToLinear("#b8c4ea"), Amount = 0.3f };
        k4.Zones[GradeZoneName.Glow] = new GradeZone { Color = HexToLinear("#ffe2b0"), Amount = 0.4f };

        var k5 = new SkyGradeKey
        {
            Elevation = 25.0f,
            Saturation = 0.9f
        };
        k5.Zones[GradeZoneName.Zenith] = new GradeZone { Color = HexToLinear("#4f8fdb"), Amount = 0.4f };
        k5.Zones[GradeZoneName.Horizon] = new GradeZone { Color = HexToLinear("#d8ecf4"), Amount = 0.35f };
        k5.Zones[GradeZoneName.Glow] = new GradeZone { Color = HexToLinear("#fff4dc"), Amount = 0.25f };

        return new SkyGrade("storybook", [k1, k2, k3, k4, k5]);
    }
}
