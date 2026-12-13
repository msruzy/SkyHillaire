using System.Numerics;

namespace PmndrsSky.Stars;

/// <summary>
/// Celestial-sphere frames for the night sky: equatorial, world (Y-up, -X east, +Y up, +Z north), and galactic.
/// Ported from pmndrs/sky/src/sky/stars/celestial.ts.
/// </summary>
public static class Celestial
{
    private const float Deg = MathF.PI / 180.0f;

    public static Vector3 EquatorialVector(float rightAscensionRad, float declinationRad)
    {
        float c = MathF.Cos(declinationRad);
        return new Vector3(c * MathF.Cos(rightAscensionRad), MathF.Sin(declinationRad), c * MathF.Sin(rightAscensionRad));
    }

    public static Vector3 EquatorialDirection(float raHours, float decDegrees)
        => EquatorialVector(raHours * 15.0f * Deg, decDegrees * Deg);

    /// <summary>
    /// Equatorial -> World rotation matrix (row-vector convention or column-vector convention matching Matrix4x4).
    /// Returns a standard column-basis Matrix4x4 where Vector3.TransformNormal(vEq, mat) transforms equatorial -> world.
    /// </summary>
    public static Matrix4x4 CelestialOrientation(float latitudeDeg, float siderealTimeRad, float northHeadingDeg = 0.0f)
    {
        float sT = MathF.Sin(siderealTimeRad);
        float cT = MathF.Cos(siderealTimeRad);
        float sL = MathF.Sin(latitudeDeg * Deg);
        float cL = MathF.Cos(latitudeDeg * Deg);

        // Rows in Three.js Matrix4 (column-major storage, row-major .set()):
        // row 0: ( sT,       0,  -cT)  -> west (-east)
        // row 1: ( cL * cT,  sL, cL * sT) -> up
        // row 2: (-sL * cT,  cL, -sL * sT) -> north
        // In System.Numerics.Matrix4x4 (row-vector v * M), transpose places those as columns so M^T * v == row * v.
        // Specifically, to transform column vector vWorld = R_y(-northHeading) * H * vEq:
        // We build the mathematical 3x3 matrix rows and store as System.Numerics Matrix4x4 for Vector3.TransformNormal,
        // AND provide a column-major float[16] / Matrix4x4 helper for GLSL mat4.
        Vector3 row0 = new(sT, 0.0f, -cT);
        Vector3 row1 = new(cL * cT, sL, cL * sT);
        Vector3 row2 = new(-sL * cT, cL, -sL * sT);

        // Rotate about +Y by -northHeadingDeg
        float angle = -northHeadingDeg * Deg;
        float ca = MathF.Cos(angle);
        float sa = MathF.Sin(angle);

        // R_y(angle) * [row0; row1; row2]
        // newRow0 = ca * row0 + sa * row2
        // newRow1 = row1
        // newRow2 = -sa * row0 + ca * row2
        Vector3 r0 = ca * row0 + sa * row2;
        Vector3 r1 = row1;
        Vector3 r2 = -sa * row0 + ca * row2;

        // Store in System.Numerics.Matrix4x4 such that Transform(v, M) computes [dot(r0,v), dot(r1,v), dot(r2,v)]
        return new Matrix4x4(
            r0.X, r1.X, r2.X, 0.0f,
            r0.Y, r1.Y, r2.Y, 0.0f,
            r0.Z, r1.Z, r2.Z, 0.0f,
            0.0f, 0.0f, 0.0f, 1.0f);
    }

    private static readonly Vector3 GalY = EquatorialDirection(12.8595f, 27.1284f);
    private static readonly Vector3 GalX = ComputeGalX();
    private static readonly Vector3 GalZ = Vector3.Normalize(Vector3.Cross(GalX, GalY));

    private static Vector3 ComputeGalX()
    {
        Vector3 centre = EquatorialDirection(17.7611f, -29.0078f);
        return Vector3.Normalize(centre - GalY * Vector3.Dot(centre, GalY));
    }

    public static Vector3 GalacticToEquatorial(float l, float b)
    {
        float cb = MathF.Cos(b);
        return GalX * (cb * MathF.Cos(l)) + GalY * MathF.Sin(b) + GalZ * (cb * MathF.Sin(l));
    }

    /// <summary>
    /// Computes World -> Galactic 3x3 rotation matrix stored in Matrix4x4 (for GLSL mat3/mat4 upload).
    /// When GLSL computes (uMilkyWayMatrix * viewDir), the 3 rows of eqToGal * worldToEq transform worldDir -> galacticDir.
    /// </summary>
    public static Matrix4x4 WorldToGalactic(in Matrix4x4 eqToWorld)
    {
        // Note: eqToWorld in System.Numerics has row-vector columns = r0, r1, r2.
        // Its mathematical 3x3 matrix E2W has rows r0, r1, r2, which are columns of System.Numerics Matrix4x4:
        // c0=(M11,M21,M31)=r0, c1=(M12,M22,M32)=r1, c2=(M13,M23,M33)=r2.
        // worldToEq = E2W^T -> columns of worldToEq are r0, r1, r2 -> i.e. System.Numerics rows (M11..M13, M21..M23, M31..M33)!
        // Let's compute W2G = eqToGal * worldToEq directly via basis vectors:
        // world basis vectors in equatorial space:
        Vector3 exInEq = new(eqToWorld.M11, eqToWorld.M21, eqToWorld.M31); // row 0 of E2W
        Vector3 eyInEq = new(eqToWorld.M12, eqToWorld.M22, eqToWorld.M32); // row 1 of E2W
        Vector3 ezInEq = new(eqToWorld.M13, eqToWorld.M23, eqToWorld.M33); // row 2 of E2W

        // Each world axis transformed to galactic space (eqToGal rows are GalX, GalY, GalZ):
        Vector3 galOfWorldX = new(Vector3.Dot(GalX, exInEq), Vector3.Dot(GalY, exInEq), Vector3.Dot(GalZ, exInEq));
        Vector3 galOfWorldY = new(Vector3.Dot(GalX, eyInEq), Vector3.Dot(GalY, eyInEq), Vector3.Dot(GalZ, eyInEq));
        Vector3 galOfWorldZ = new(Vector3.Dot(GalX, ezInEq), Vector3.Dot(GalY, ezInEq), Vector3.Dot(GalZ, ezInEq));

        // Store in System.Numerics Matrix4x4 so GLSL (column-major) sees columns (galOfWorldX, galOfWorldY, galOfWorldZ),
        // i.e. M * viewDir = viewDir.x * galOfWorldX + viewDir.y * galOfWorldY + viewDir.z * galOfWorldZ!
        return new Matrix4x4(
            galOfWorldX.X, galOfWorldX.Y, galOfWorldX.Z, 0.0f,
            galOfWorldY.X, galOfWorldY.Y, galOfWorldY.Z, 0.0f,
            galOfWorldZ.X, galOfWorldZ.Y, galOfWorldZ.Z, 0.0f,
            0.0f, 0.0f, 0.0f, 1.0f);
    }
}
