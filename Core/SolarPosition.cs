using System.Numerics;

namespace PmndrsSky.Core;

/// <summary>
/// NOAA solar-position calculator and compass heading helpers.
/// Ported from pmndrs/sky/src/solarPosition.ts and sky/compass.ts.
/// </summary>
public static class SolarPosition
{
    private const double Deg2Rad = Math.PI / 180.0;
    private const double Rad2Deg = 180.0 / Math.PI;
    private const double ObliquityRad = 23.439 * Deg2Rad;

    public static double FractionalYear(double dayOfYear, double timeOfDay)
        => (2.0 * Math.PI / 365.0) * (dayOfYear - 1.0 + (timeOfDay - 12.0) / 24.0);

    public static double EquationOfTime(double gamma)
        => 229.18 * (
            0.000075 +
            0.001868 * Math.Cos(gamma) -
            0.032077 * Math.Sin(gamma) -
            0.014615 * Math.Cos(2.0 * gamma) -
            0.040849 * Math.Sin(2.0 * gamma));

    public static double SolarHourAngleDeg(double timeOfDay, double dayOfYear)
    {
        double tst = timeOfDay * 60.0 + EquationOfTime(FractionalYear(dayOfYear, timeOfDay));
        return tst / 4.0 - 180.0;
    }

    public static (float ElevationDeg, float AzimuthDeg) Compute(
        double timeOfDay = 12.0,
        double dayOfYear = 172.0,
        double latitudeDeg = 37.7)
    {
        double latRad = latitudeDeg * Deg2Rad;
        double gamma = FractionalYear(dayOfYear, timeOfDay);

        double decl =
            0.006918 -
            0.399912 * Math.Cos(gamma) +
            0.070257 * Math.Sin(gamma) -
            0.006758 * Math.Cos(2.0 * gamma) +
            0.000907 * Math.Sin(2.0 * gamma) -
            0.002697 * Math.Cos(3.0 * gamma) +
            0.001480 * Math.Sin(3.0 * gamma);

        double ha = SolarHourAngleDeg(timeOfDay, dayOfYear) * Deg2Rad;

        double cosZenith = Math.Sin(latRad) * Math.Sin(decl) + Math.Cos(latRad) * Math.Cos(decl) * Math.Cos(ha);
        double zenith = Math.Acos(Math.Clamp(cosZenith, -1.0, 1.0));
        double elevation = 90.0 - zenith * Rad2Deg;

        double denom = Math.Cos(latRad) * Math.Sin(zenith);
        double cosAz = (Math.Sin(decl) - Math.Sin(latRad) * Math.Cos(zenith)) / (Math.Abs(denom) > 1e-9 ? denom : 1e-9);
        double azimuth = Math.Acos(Math.Clamp(cosAz, -1.0, 1.0)) * Rad2Deg;
        if (ha > 0.0) azimuth = 360.0 - azimuth;

        return ((float)elevation, (float)azimuth);
    }

    public static (double RightAscension, double Declination) SolarEquatorial(double timeOfDay = 12.0, double dayOfYear = 172.0)
    {
        double n = dayOfYear - 1.0 + (timeOfDay - 12.0) / 24.0;
        double meanLongitude = (280.46 + 0.9856474 * n) * Deg2Rad;
        double meanAnomaly = (357.528 + 0.9856003 * n) * Deg2Rad;
        double eclipticLongitude = meanLongitude + (1.915 * Math.Sin(meanAnomaly) + 0.02 * Math.Sin(2.0 * meanAnomaly)) * Deg2Rad;

        double rightAscension = Math.Atan2(Math.Cos(ObliquityRad) * Math.Sin(eclipticLongitude), Math.Cos(eclipticLongitude));
        double declination = Math.Asin(Math.Sin(ObliquityRad) * Math.Sin(eclipticLongitude));
        return (rightAscension, declination);
    }

    public static double LocalSiderealTime(double timeOfDay = 12.0, double dayOfYear = 172.0)
    {
        double hourAngle = SolarHourAngleDeg(timeOfDay, dayOfYear) * Deg2Rad;
        return SolarEquatorial(timeOfDay, dayOfYear).RightAscension + hourAngle;
    }

    /// <summary>
    /// Converts compass azimuth (0 = north, 90 = east, clockwise) + northHeading into world spherical theta from +Z.
    /// North = +Z (heading 0) yields right-handed frame: -X east, +Y up, +Z north.
    /// </summary>
    public static float CompassToThetaDeg(float azimuthDeg, float northHeadingDeg)
        => -(azimuthDeg + northHeadingDeg);

    public static Vector3 DirectionFromElevationAzimuth(float elevationDeg, float azimuthDeg, float northHeadingDeg = 0f)
    {
        float phi = (90.0f - elevationDeg) * (float)Deg2Rad;
        float theta = CompassToThetaDeg(azimuthDeg, northHeadingDeg) * (float)Deg2Rad;
        float sinPhi = MathF.Sin(phi);
        return Vector3.Normalize(new Vector3(
            sinPhi * MathF.Sin(theta),
            MathF.Cos(phi),
            sinPhi * MathF.Cos(theta)));
    }
}
