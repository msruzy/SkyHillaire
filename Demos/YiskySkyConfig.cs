using System.Numerics;

namespace PmndrsSky.Demos;

public sealed class YiskySkyConfig
{
    // Sky & Time
    public float TimeOfDay { get; set; } = 13.5f;
    public float CloudCoverage { get; set; } = 0.45f;
    public float CloudDensity { get; set; } = 1.2f;
    public float CloudAltitudeKm { get; set; } = 3.5f;

    // Exposure & Auto Exposure
    public bool AutoExposureEnabled { get; set; } = true;
    public float Exposure { get; set; } = 1.0f;
    public float ExposureSpeed { get; set; } = 2.0f;

    // Post Effects
    public bool BloomEnabled { get; set; } = true;
    public float BloomStrength { get; set; } = 0.15f;
    
    public bool GlareEnabled { get; set; } = true;
    public float GlareStrength { get; set; } = 0.40f;

    // Color Grading & Display Transform
    public int TonemapMode { get; set; } = 1; // 0 = ACES, 1 = AgX, 2 = Neutral, 3 = Linear
    public float Saturation { get; set; } = 1.05f;
    public float Contrast { get; set; } = 1.02f;
    public bool DitherEnabled { get; set; } = true;
}
