namespace PmndrsSky.Core;

public enum SkyQuality
{
    Low,
    Medium,
    High
}

public readonly record struct LutSize2D(int Width, int Height);
public readonly record struct LutSize3D(int Width, int Height, int Depth, float KmPerSlice);

public sealed class LutResolutions
{
    public LutSize2D Transmittance { get; init; } = new(256, 64);
    public LutSize2D MultiScatter { get; init; } = new(32, 32);
    public LutSize2D SkyView { get; init; } = new(192, 108);
    public LutSize3D AerialPerspective { get; init; } = new(32, 32, 32, 8.0f);

    public static LutResolutions FromQuality(SkyQuality quality) => quality switch
    {
        SkyQuality.Low => new LutResolutions
        {
            Transmittance = new(128, 32),
            MultiScatter = new(16, 16),
            SkyView = new(96, 54),
            AerialPerspective = new(24, 24, 24, 10.67f)
        },
        SkyQuality.Medium => new LutResolutions(),
        SkyQuality.High => new LutResolutions
        {
            Transmittance = new(512, 128),
            MultiScatter = new(64, 64),
            SkyView = new(256, 144),
            AerialPerspective = new(48, 48, 40, 6.4f)
        },
        _ => new LutResolutions()
    };
}
