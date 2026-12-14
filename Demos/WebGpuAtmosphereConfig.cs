using System.Numerics;

namespace PmndrsSky.Demos;

public sealed class WebGpuAtmosphereConfig
{
    // Sun settings
    public float SunElevDeg { get; set; } = 15.0f;
    public float SunAzimDeg { get; set; } = 180.0f;
    public float SunDiskDiameter { get; set; } = 2.3f;
    public float SunDiskIlluminance { get; set; } = 65.0f;
    public Vector3 SunColor { get; set; } = Vector3.One;

    // Second Sun / Moon settings
    public bool DualSunEnabled { get; set; } = true;
    public float MoonElevDeg { get; set; } = 25.0f;
    public float MoonAzimDeg { get; set; } = 45.0f;
    public float MoonDiskDiameter { get; set; } = 1.2f;
    public float MoonDiskIlluminance { get; set; } = 25.0f;
    public Vector3 MoonColor { get; set; } = new(0.85f, 0.90f, 1.0f);

    // Atmosphere physical parameters matching webgpu-sky-atmosphere
    public float BottomRadiusKm { get; set; } = 6360.0f;
    public float AtmosphereHeightKm { get; set; } = 100.0f;
    
    public float RayleighScaleHeightKm { get; set; } = 8.0f;
    public Vector3 RayleighScattering { get; set; } = new(0.05802f, 0.13558f, 0.33100f);

    public float MieScaleHeightKm { get; set; } = 1.2f;
    public Vector3 MieScattering { get; set; } = new(0.3996f, 0.3996f, 0.3996f);
    public Vector3 MieExtinction { get; set; } = new(0.4440f, 0.4440f, 0.4440f);

    public Vector3 OzoneAbsorption { get; set; } = new(0.0650f, 0.1881f, 0.0085f);
    public Vector3 GroundAlbedo { get; set; } = new(0.4f, 0.4f, 0.4f);

    // Render Settings & Debug Views
    public bool UseRayMarching { get; set; } = false;
    public int RayMarchMinSpp { get; set; } = 14;
    public int RayMarchMaxSpp { get; set; } = 30;
    public bool ColoredTransmittance { get; set; } = false;
    public bool RayMarchDistantSky { get; set; } = true;

    public bool ShowTransmittanceLut { get; set; }
    public bool ShowMultiScatteringLut { get; set; }
    public bool ShowSkyViewLut { get; set; }
    public bool ShowAerialPerspectiveLut { get; set; }
    public int AerialPerspectiveSlice { get; set; } = 0;
}
