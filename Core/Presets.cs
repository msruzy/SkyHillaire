using System.Numerics;

namespace PmndrsSky.Core;

public enum SkyPresetKind
{
    Earth,
    Mars,
    Titan
}

public static class Presets
{
    public static AtmosphereParams Earth => AtmosphereParams.Earth;

    public static AtmosphereParams Mars
    {
        get
        {
            var p = AtmosphereParams.Earth;
            p.BottomRadius = 3389.5f;
            p.TopRadius = 3449.5f;
            p.RayleighScattering = new Vector3(0.003f, 0.0024f, 0.0014f);
            p.RayleighDensityExpScale = -1.0f / 11.0f;
            p.MieScattering = new Vector3(0.018f, 0.012f, 0.006f);
            p.MieExtinction = new Vector3(0.02f, 0.013f, 0.007f);
            p.MieAbsorption = new Vector3(0.002f, 0.001f, 0.001f);
            p.MiePhaseG = 0.76f;
            p.MieDensityExpScale = -1.0f / 10.0f;
            p.AbsorptionExtinction = Vector3.Zero;
            p.GroundAlbedo = new Vector3(0.45f, 0.30f, 0.18f);
            return p;
        }
    }

    public static AtmosphereParams Titan
    {
        get
        {
            var p = AtmosphereParams.Earth;
            p.BottomRadius = 2575.0f;
            p.TopRadius = 2775.0f;
            p.RayleighScattering = new Vector3(0.0008f, 0.001f, 0.0014f);
            p.RayleighDensityExpScale = -1.0f / 25.0f;
            p.MieScattering = new Vector3(0.02f, 0.011f, 0.004f);
            p.MieExtinction = new Vector3(0.025f, 0.014f, 0.006f);
            p.MieAbsorption = new Vector3(0.005f, 0.003f, 0.002f);
            p.MiePhaseG = 0.85f;
            p.MieDensityExpScale = -1.0f / 40.0f;
            p.AbsorptionExtinction = Vector3.Zero;
            p.GroundAlbedo = new Vector3(0.20f, 0.13f, 0.06f);
            return p;
        }
    }

    public static AtmosphereParams Get(SkyPresetKind preset) => preset switch
    {
        SkyPresetKind.Earth => Earth,
        SkyPresetKind.Mars => Mars,
        SkyPresetKind.Titan => Titan,
        _ => Earth
    };
}
