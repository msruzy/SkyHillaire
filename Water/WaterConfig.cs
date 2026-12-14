namespace PmndrsSky.Water;

public enum WaterOceanPreset
{
    GoldenSunset = 0,
    CalmGlassySwell = 1,
    StormyNorthAtlantic = 2,
    DeepBlueOffshore = 3
}

/// <summary>
/// Tunable parameters matching html-water-effect (P in js/main.js).
/// </summary>
public sealed class WaterConfig
{
    // Wind sea & swell spectrum (JONSWAP + Donelan-Banner)
    public float WindSpeed { get; set; } = 7.0f;       // m/s at 10 m
    public float WindDirDeg { get; set; } = 118.0f;    // deg, direction waves travel (90 = +Z towards viewer)
    public float FetchKm { get; set; } = 90.0f;        // km
    public float SwellHs { get; set; } = 1.8f;         // m significant wave height
    public float SwellLength { get; set; } = 120.0f;   // m peak wavelength
    public float SwellDirDeg { get; set; } = 94.0f;    // deg
    public float SwellSpread { get; set; } = 48.0f;    // cos^2s exponent
    public float Choppiness { get; set; } = 1.25f;

    // Water optics & foam
    public float Turbidity { get; set; } = 1.6f;       // coastal sediment / plankton body brightness
    public float Foam { get; set; } = 1.0f;

    // Sun, atmosphere, clouds & AgX post-processing
    public float SunElevDeg { get; set; } = 2.6f;
    public float SunAzimDeg { get; set; } = 4.0f;
    public float Exposure { get; set; } = 1.35f;
    public float Haze { get; set; } = 3.0f;
    public float Clouds { get; set; } = 0.40f;
    public float Veil { get; set; } = 0.36f;
    public float Bloom { get; set; } = 0.10f;

    // Viewport & simulation behavior
    public bool KeepAboveWaves { get; set; } = true;
    public int DebugMode { get; set; } = 0;            // matches F.post.w debug channels (0 = final render)
    public int ActiveNodes { get; set; }
    public float WaterHeightUnderCamera { get; set; }

    // Dirty flags triggering spectrum / LUT / cubemap rebuilds
    public bool DirtySpectrum { get; set; } = true;
    public bool DirtyLut { get; set; } = true;
    public int EnvFullRefreshFrames { get; set; } = 2;

    public void MarkSpectrumDirty()
    {
        DirtySpectrum = true;
        EnvFullRefreshFrames = Math.Max(EnvFullRefreshFrames, 2);
    }

    public void MarkLutDirty()
    {
        DirtyLut = true;
        EnvFullRefreshFrames = Math.Max(EnvFullRefreshFrames, 2);
    }

    public void MarkEnvDirty()
    {
        EnvFullRefreshFrames = Math.Max(EnvFullRefreshFrames, 2);
    }

    public void ApplyPreset(WaterOceanPreset preset)
    {
        switch (preset)
        {
            case WaterOceanPreset.GoldenSunset:
                WindSpeed = 7.0f;
                WindDirDeg = 118.0f;
                FetchKm = 90.0f;
                SwellHs = 1.8f;
                SwellLength = 120.0f;
                SwellDirDeg = 94.0f;
                SwellSpread = 48.0f;
                Choppiness = 1.25f;
                Turbidity = 1.6f;
                Foam = 1.0f;
                SunElevDeg = 2.6f;
                SunAzimDeg = 4.0f;
                Exposure = 1.35f;
                Haze = 3.0f;
                Clouds = 0.40f;
                Veil = 0.36f;
                Bloom = 0.10f;
                break;

            case WaterOceanPreset.CalmGlassySwell:
                WindSpeed = 3.2f;
                WindDirDeg = 110.0f;
                FetchKm = 40.0f;
                SwellHs = 1.1f;
                SwellLength = 160.0f;
                SwellDirDeg = 90.0f;
                SwellSpread = 72.0f;
                Choppiness = 0.95f;
                Turbidity = 0.9f;
                Foam = 0.4f;
                SunElevDeg = 8.5f;
                SunAzimDeg = 12.0f;
                Exposure = 1.15f;
                Haze = 1.8f;
                Clouds = 0.25f;
                Veil = 0.22f;
                Bloom = 0.08f;
                break;

            case WaterOceanPreset.StormyNorthAtlantic:
                WindSpeed = 16.5f;
                WindDirDeg = 135.0f;
                FetchKm = 420.0f;
                SwellHs = 3.6f;
                SwellLength = 180.0f;
                SwellDirDeg = 105.0f;
                SwellSpread = 28.0f;
                Choppiness = 1.48f;
                Turbidity = 1.35f;
                Foam = 2.25f;
                SunElevDeg = 14.0f;
                SunAzimDeg = -28.0f;
                Exposure = 1.25f;
                Haze = 6.2f;
                Clouds = 0.78f;
                Veil = 0.72f;
                Bloom = 0.06f;
                break;

            case WaterOceanPreset.DeepBlueOffshore:
                WindSpeed = 9.0f;
                WindDirDeg = 125.0f;
                FetchKm = 250.0f;
                SwellHs = 1.5f;
                SwellLength = 110.0f;
                SwellDirDeg = 95.0f;
                SwellSpread = 45.0f;
                Choppiness = 1.20f;
                Turbidity = 0.35f;
                Foam = 0.95f;
                SunElevDeg = 28.0f;
                SunAzimDeg = 22.0f;
                Exposure = 0.95f;
                Haze = 1.2f;
                Clouds = 0.32f;
                Veil = 0.15f;
                Bloom = 0.07f;
                break;
        }

        DirtySpectrum = true;
        DirtyLut = true;
        EnvFullRefreshFrames = 2;
    }
}
