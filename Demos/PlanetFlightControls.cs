using System.Numerics;

namespace PmndrsSky.Demos;

/// <summary>
/// Direct C# port of pmndrs/sky/src/demo/planetFlightControls.ts.
/// Tangent-plane look around local radial up + damped exponential radial altitude wheel (25m..500km).
/// </summary>
public sealed class PlanetFlightControls
{
    private const float MaxPitchRad = 89.0f * (MathF.PI / 180.0f);
    private const float AltitudeWheelFactor = 1.08f;

    public float MinAltitudeM { get; set; } = 25.0f;
    public float MaxAltitudeM { get; set; } = 500_000.0f;
    public float LookSpeed { get; set; } = 0.0022f;
    public float SmoothTime { get; set; } = 0.1f;

    private Vector3 _planetCenter;
    private float _bottomRadiusM;

    private Vector3 _basisForward;
    private Vector3 _basisRight;

    private float _yawCurrent;
    private float _yawTarget;
    private float _pitchCurrent;
    private float _pitchTarget;
    private float _altitudeCurrent;
    private float _altitudeTarget;

    public float AltitudeM => _altitudeCurrent;
    public float PitchRad => _pitchCurrent;

    public void Reset(in Vector3 position, in Vector3 forward, in Vector3 planetCenter, float bottomRadiusM)
    {
        _planetCenter = planetCenter;
        _bottomRadiusM = bottomRadiusM;

        PlanetCameraFrame frame = PlanetScaleUtils.GetPlanetCameraFrame(position, planetCenter, bottomRadiusM);
        float alt = Math.Clamp(frame.AltitudeM, MinAltitudeM, MaxAltitudeM);
        _altitudeCurrent = _altitudeTarget = alt;

        Vector3 up = frame.Up;
        Vector3 tangentForward = forward - up * Vector3.Dot(forward, up);
        if (tangentForward.LengthSquared() < 1e-8f)
        {
            Vector3 fallback = MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            tangentForward = fallback - up * Vector3.Dot(fallback, up);
        }
        _basisForward = Vector3.Normalize(tangentForward);
        _basisRight = Vector3.Normalize(Vector3.Cross(_basisForward, up));

        _yawCurrent = _yawTarget = 0.0f;
        float pitch0 = MathF.Asin(Math.Clamp(Vector3.Dot(Vector3.Normalize(forward), up), -1.0f, 1.0f));
        _pitchCurrent = _pitchTarget = Math.Clamp(pitch0, -MaxPitchRad, MaxPitchRad);
    }

    public void OnDrag(float dx, float dy)
    {
        _yawTarget += dx * LookSpeed;
        _pitchTarget = Math.Clamp(_pitchTarget - dy * LookSpeed, -MaxPitchRad, MaxPitchRad);
    }

    public void OnWheel(float wheelDeltaY)
    {
        if (MathF.Abs(wheelDeltaY) < 1e-4f) return;
        float ticks = -wheelDeltaY; // Scroll up lowers altitude toward surface, scroll down ascends
        _altitudeTarget = Math.Clamp(_altitudeTarget * MathF.Pow(AltitudeWheelFactor, ticks), MinAltitudeM, MaxAltitudeM);
    }

    public void SetAltitudeM(float m, bool immediate = false)
    {
        _altitudeTarget = Math.Clamp(m, MinAltitudeM, MaxAltitudeM);
        if (immediate) _altitudeCurrent = _altitudeTarget;
    }

    public void SetPitchRad(float pitchRad, bool immediate = false)
    {
        _pitchTarget = Math.Clamp(pitchRad, -MaxPitchRad, MaxPitchRad);
        if (immediate) _pitchCurrent = _pitchTarget;
    }

    public void Update(float deltaSeconds, out Vector3 outPos, out Vector3 outForward, out Vector3 outUp)
    {
        float damping = 1.0f - MathF.Exp(-deltaSeconds / MathF.Max(SmoothTime, 1e-4f));
        _yawCurrent += (_yawTarget - _yawCurrent) * damping;
        _pitchCurrent += (_pitchTarget - _pitchCurrent) * damping;
        _altitudeCurrent += (_altitudeTarget - _altitudeCurrent) * damping;

        outUp = Vector3.UnitY; // At origin cap (0, bottomRadiusM + alt, 0)
        float cosPitch = MathF.Cos(_pitchCurrent);
        outForward = Vector3.Normalize(
            _basisForward * (MathF.Cos(_yawCurrent) * cosPitch) +
            _basisRight * (MathF.Sin(_yawCurrent) * cosPitch) +
            outUp * MathF.Sin(_pitchCurrent));

        outPos = _planetCenter + outUp * (_bottomRadiusM + _altitudeCurrent);
    }
}
