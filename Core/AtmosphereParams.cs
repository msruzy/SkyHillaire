using System.Numerics;

namespace PmndrsSky.Core;

/// <summary>
/// Hillaire 2020 / Bruneton atmosphere parameter bundle.
/// Units: kilometers for radii/altitudes, 1/km for scattering & extinction coefficients.
/// </summary>
public sealed class AtmosphereParams
{
    // Planet / atmosphere geometry (km)
    public float BottomRadius { get; set; } = 6360.0f;
    public float TopRadius { get; set; } = 6460.0f;

    // Rayleigh
    public Vector3 RayleighScattering { get; set; } = new(0.005802f, 0.013558f, 0.0331f);
    public float RayleighDensityExpScale { get; set; } = -1.0f / 8.0f;

    // Mie
    public Vector3 MieScattering { get; set; } = new(0.003996f, 0.003996f, 0.003996f);
    public Vector3 MieExtinction { get; set; } = new(0.00444f, 0.00444f, 0.00444f);
    public Vector3 MieAbsorption { get; set; } = new(0.000444f, 0.000444f, 0.000444f);
    public float MiePhaseG { get; set; } = 0.8f;
    public float MieDensityExpScale { get; set; } = -1.0f / 1.2f;

    // Ozone absorption (Bruneton tent, two linear segments around 25 km)
    public Vector3 AbsorptionExtinction { get; set; } = new(0.00065f, 0.001881f, 0.000085f);
    public float AbsorptionDensity0LayerWidth { get; set; } = 25.0f;
    public float AbsorptionDensity0ConstantTerm { get; set; } = -2.0f / 3.0f;
    public float AbsorptionDensity0LinearTerm { get; set; } = 1.0f / 15.0f;
    public float AbsorptionDensity1ConstantTerm { get; set; } = 8.0f / 3.0f;
    public float AbsorptionDensity1LinearTerm { get; set; } = -1.0f / 15.0f;

    // Ground albedo used by multi-scattering LUT and Sky-View ground bounce
    public Vector3 GroundAlbedo { get; set; } = new(0.1f, 0.1f, 0.1f);

    // Unreal's MultiScatteringFactor: gain on multiple-scattering term (1 = physical)
    public float MultiScatteringFactor { get; set; } = 1.0f;

    // Sun
    public float SunAngularRadius { get; set; } = 0.004675f; // radians (~0.268 deg)
    public Vector3 SunIlluminance { get; set; } = Vector3.One;

    public AtmosphereParams Clone() => new()
    {
        BottomRadius = BottomRadius,
        TopRadius = TopRadius,
        RayleighScattering = RayleighScattering,
        RayleighDensityExpScale = RayleighDensityExpScale,
        MieScattering = MieScattering,
        MieExtinction = MieExtinction,
        MieAbsorption = MieAbsorption,
        MiePhaseG = MiePhaseG,
        MieDensityExpScale = MieDensityExpScale,
        AbsorptionExtinction = AbsorptionExtinction,
        AbsorptionDensity0LayerWidth = AbsorptionDensity0LayerWidth,
        AbsorptionDensity0ConstantTerm = AbsorptionDensity0ConstantTerm,
        AbsorptionDensity0LinearTerm = AbsorptionDensity0LinearTerm,
        AbsorptionDensity1ConstantTerm = AbsorptionDensity1ConstantTerm,
        AbsorptionDensity1LinearTerm = AbsorptionDensity1LinearTerm,
        GroundAlbedo = GroundAlbedo,
        MultiScatteringFactor = MultiScatteringFactor,
        SunAngularRadius = SunAngularRadius,
        SunIlluminance = SunIlluminance,
    };

    public static AtmosphereParams Earth => new();
}
