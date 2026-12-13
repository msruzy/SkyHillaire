using System.Numerics;
using Vortice.Vulkan;
using PmndrsSky.Core;
using static Vortice.Vulkan.Vulkan;

namespace PmndrsSky.Sky;

public enum HazePolicy { Auto = 0, AerialPerspective = 1, Raymarch = 2 }
public enum PostProcessMode { None = 0, AerialPerspectiveHaze = 1, HeightFog = 2 }
public enum ToneMapperMode { AcesFilmic = 0, AgX = 1, Neutral = 2, Linear = 3 }
public enum SkyGradePreset { None = 0, BlueNight = 1, Storybook = 2 }

public sealed class SkyConfig
{
    public SkyPresetKind Preset { get; set; } = SkyPresetKind.Earth;
    public SkyQuality Quality { get; set; } = SkyQuality.Medium;
    public int CubeSize { get; set; } = 256;
    public float Exposure { get; set; } = 40.0f; // Sky luminanceScale
    public float Turbidity { get; set; } = 1.0f;
    public bool MirrorBelowHorizon { get; set; } = true;

    // Solar / Time
    public bool ManualSun { get; set; } = false;
    public float TimeOfDay { get; set; } = 16.5f;
    public float Latitude { get; set; } = 37.7f;
    public float DayOfYear { get; set; } = 172.0f;
    public float NorthHeadingDeg { get; set; } = 0.0f;
    public float ManualElevationDeg { get; set; } = 15.0f;
    public float ManualAzimuthDeg { get; set; } = 180.0f;
    public Vector3 SunColor { get; set; } = Vector3.One;
    public Vector3 SkyLuminanceFactor { get; set; } = Vector3.One;

    // Sun Disc & Light
    public bool SunDiscVisible { get; set; } = true;
    public float SunDiscAngularDiameterDeg { get; set; } = 0.535f;
    public float SunDiscEdgeSoftness { get; set; } = 0.05f;
    public float SunDiscIntensity { get; set; } = 6.0f;
    public float SunLightIntensity { get; set; } = 1.0f;

    // Moon Disc & Light
    public bool MoonEnabled { get; set; } = true;
    public bool MoonFollowSun { get; set; } = true;
    public float MoonPhase { get; set; } = 0.35f;
    public bool MoonPhaseShading { get; set; } = true;
    public bool MoonDaylightFade { get; set; } = true;
    public float MoonDiscAngularDiameterDeg { get; set; } = 0.52f;
    public float MoonDiscIntensity { get; set; } = 1.5f;
    public float MoonLightIntensity { get; set; } = 0.25f;
    public Vector3 MoonColor { get; set; } = new(0.85f, 0.90f, 1.0f);
    public float MoonManualElevationDeg { get; set; } = 25.0f;
    public float MoonManualAzimuthDeg { get; set; } = 90.0f;

    // Stars & Milky Way
    public bool StarsEnabled { get; set; } = true;
    public float StarIntensity { get; set; } = 1.0f;
    public float StarSize { get; set; } = 0.7f;
    public float StarMagContrast { get; set; } = 0.75f;
    public float StarContrast { get; set; } = 40.0f;
    public float StarTwinkle { get; set; } = 0.25f;
    public float MilkyWayIntensity { get; set; } = 0.6f;
    public float MilkyWayContrast { get; set; } = 2.5f;

    // Post-processing (Haze / Fog / Tonemap)
    public PostProcessMode PostMode { get; set; } = PostProcessMode.AerialPerspectiveHaze;
    public float HazeStrength { get; set; } = 1.0f;
    public HazePolicy HazePolicy { get; set; } = HazePolicy.Auto;
    public float ApDistanceScale { get; set; } = 1.0f;
    public float HazeAltStartKm { get; set; } = 50.0f;
    public float HazeAltEndKm { get; set; } = 100.0f;
    public bool ShadowedHazeShafts { get; set; } = true;
    public float ShadowMarchMaxDistM { get; set; } = 250.0f;
    public int ShadowMarchSteps { get; set; } = 24;

    public float FogDensity { get; set; } = 0.8f;
    public float FogHeightFalloffM { get; set; } = 40.0f;
    public float FogBaseHeightM { get; set; } = 0.0f;
    public float FogMaxOpacity { get; set; } = 0.95f;
    public float FogNightBlur { get; set; } = 0.4f;

    public ToneMapperMode ToneMapper { get; set; } = ToneMapperMode.AcesFilmic;
    public float ToneMapExposure { get; set; } = 1.0f;
    public float DitherStrength { get; set; } = 1.0f;
    public SkyGradePreset GradePreset { get; set; } = SkyGradePreset.None;
}
