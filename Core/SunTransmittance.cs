using System.Numerics;

namespace PmndrsSky.Core;

/// <summary>
/// CPU twin of the Transmittance LUT for synchronous SkySun lighting.
/// Ported from pmndrs/sky/src/core/sunTransmittance.ts.
/// </summary>
public static class SunTransmittance
{
    private const int SampleCount = 40;
    private const float SegmentT = 0.3f;

    public static float HorizonCosZenith(float r, float bottomRadius)
    {
        float k = bottomRadius / MathF.Max(r, bottomRadius);
        return -MathF.Sqrt(MathF.Max(0.0f, 1.0f - k * k));
    }

    public static float SunDiscVisibleFraction(float elevationRad, float angularRadiusRad)
    {
        if (!(angularRadiusRad > 0.0f))
            return elevationRad >= 0.0f ? 1.0f : 0.0f;

        float x = Math.Clamp(elevationRad / angularRadiusRad, -1.0f, 1.0f);
        return (MathF.Acos(-x) + x * MathF.Sqrt(MathF.Max(0.0f, 1.0f - x * x))) / MathF.PI;
    }

    public static Vector3 ComputeToSun(float altitudeKm, float cosZenith, AtmosphereParams p)
    {
        float bottom = p.BottomRadius;
        float top = p.TopRadius;
        float r = Math.Clamp(bottom + altitudeKm, bottom, top);
        float mu = Math.Clamp(cosZenith, -1.0f, 1.0f);

        if (mu < HorizonCosZenith(r, bottom))
            return Vector3.Zero;

        float tMax = MathF.Max(0.0f, -r * mu + MathF.Sqrt(MathF.Max(0.0f, r * r * (mu * mu - 1.0f) + top * top)));
        float sinZ = MathF.Sqrt(MathF.Max(0.0f, 1.0f - mu * mu));

        Vector3 od = Vector3.Zero;
        float tPrev = 0.0f;

        for (int s = 0; s < SampleCount; s++)
        {
            float t = (tMax * (s + SegmentT)) / SampleCount;
            float dt = t - tPrev;
            tPrev = t;

            float px = t * sinZ;
            float py = r + t * mu;
            float height = MathF.Sqrt(px * px + py * py) - bottom;

            float densityMie = MathF.Exp(p.MieDensityExpScale * height);
            float densityRay = MathF.Exp(p.RayleighDensityExpScale * height);
            float ozoneTent = height < p.AbsorptionDensity0LayerWidth
                ? p.AbsorptionDensity0LinearTerm * height + p.AbsorptionDensity0ConstantTerm
                : p.AbsorptionDensity1LinearTerm * height + p.AbsorptionDensity1ConstantTerm;
            float densityOzo = Math.Clamp(ozoneTent, 0.0f, 1.0f);

            od += (p.MieExtinction * densityMie + p.RayleighScattering * densityRay + p.AbsorptionExtinction * densityOzo) * dt;
        }

        return new Vector3(MathF.Exp(-od.X), MathF.Exp(-od.Y), MathF.Exp(-od.Z));
    }
}
