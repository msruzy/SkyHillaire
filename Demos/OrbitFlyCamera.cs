using System.Numerics;
using PmndrsSky.Sky;

namespace PmndrsSky.Demos;

public enum CameraControlMode
{
    Orbit = 0,
    FreeFly = 1,
    PlanetFlight = 2,
    SpaceToGroundDescent = 3
}

/// <summary>
/// Unified camera rig handling Orbit (damped target/distance + auto-rotate),
/// FreeFly (WASD/QE), PlanetFlight (25m..500km radial controls), and
/// SpaceToGroundDescent (07-space-to-ground.html 400km -> 300m exponential descent).
/// </summary>
public sealed class OrbitFlyCamera
{
    // Exact 07-space-to-ground constants
    private const float DescentStartAltM = 400_000.0f;
    private const float DescentEndAltM = 300.0f;
    private const float DescentDurationS = 45.0f;
    private const float DescentEaseK = 5.0f;
    private const float DescentStartPitchRad = -45.0f * (MathF.PI / 180.0f);
    private const float DescentEndPitchRad = -2.0f * (MathF.PI / 180.0f);
    private const float DescentStartYawRad = 0.0f;
    private const float DescentEndYawRad = 20.0f * (MathF.PI / 180.0f);
    private const float ExposureAtSpace = 0.15f;
    private const float ExposureAtSurface = 0.65f;

    public CameraControlMode Mode { get; private set; } = CameraControlMode.Orbit;
    public Vector3 Position { get; private set; } = new(0, 3, 12);
    public Vector3 Forward { get; private set; } = new(0, 0, -1);
    public Vector3 Up { get; private set; } = Vector3.UnitY;

    public float FovDeg { get; set; } = 60.0f;
    public float NearPlane { get; set; } = 0.5f;
    public float FarPlane { get; set; } = 200_000.0f;

    // Orbit state
    private Vector3 _orbitTarget = Vector3.Zero;
    private float _orbitDistance = 12.0f;
    private float _orbitYaw;
    private float _orbitPitch;
    public bool AutoRotate { get; set; }
    public float AutoRotateSpeed { get; set; } = 0.08f;

    // FreeFly state
    private float _flyYaw;
    private float _flyPitch;
    public float FlySpeed { get; set; } = 30.0f;
    public float MinFloorY { get; set; } = 0.2f;

    // Planet / Space-to-ground state
    public PlanetFlightControls PlanetFlight { get; } = new();
    private Vector3 _planetCenter = new(0, -6360_000.0f, 0);
    private float _bottomRadiusM = 6360_000.0f;
    private float _descentElapsed;
    public bool DescentActive { get; private set; }
    public float DescentProgress => Math.Clamp(_descentElapsed / DescentDurationS, 0.0f, 1.0f);

    public float PlanetAltitudeM =>
        Mode is CameraControlMode.PlanetFlight or CameraControlMode.SpaceToGroundDescent
            ? MathF.Max(0.0f, Vector3.Distance(Position, _planetCenter) - _bottomRadiusM)
            : MathF.Max(0.0f, Position.Y);

    public void ConfigureOrbit(
        in Vector3 position,
        in Vector3 target,
        float fovDeg = 60.0f,
        float nearPlane = 0.5f,
        float farPlane = 200_000.0f,
        bool autoRotate = false,
        float autoRotateSpeed = 0.08f)
    {
        Mode = CameraControlMode.Orbit;
        Position = position;
        _orbitTarget = target;
        FovDeg = fovDeg;
        NearPlane = nearPlane;
        FarPlane = farPlane;
        AutoRotate = autoRotate;
        AutoRotateSpeed = autoRotateSpeed;

        Vector3 offset = position - target;
        _orbitDistance = MathF.Max(0.2f, offset.Length());
        Vector3 dir = offset / _orbitDistance;
        _orbitPitch = MathF.Asin(Math.Clamp(dir.Y, -0.999f, 0.999f));
        _orbitYaw = MathF.Atan2(dir.X, dir.Z);
        UpdateOrbitVectors();
    }

    public void ConfigureFreeFly(
        in Vector3 position,
        in Vector3 target,
        float fovDeg = 60.0f,
        float nearPlane = 0.5f,
        float farPlane = 200_000.0f,
        float speed = 40.0f,
        float minFloorY = 0.2f)
    {
        Mode = CameraControlMode.FreeFly;
        Position = position;
        FovDeg = fovDeg;
        NearPlane = nearPlane;
        FarPlane = farPlane;
        FlySpeed = speed;
        MinFloorY = minFloorY;

        Vector3 dir = Vector3.Normalize(target - position);
        Forward = dir;
        Up = Vector3.UnitY;
        _flyPitch = MathF.Asin(Math.Clamp(dir.Y, -0.999f, 0.999f));
        _flyYaw = MathF.Atan2(dir.X, -dir.Z);
    }

    public void ConfigurePlanetFlight(
        float bottomRadiusKm,
        float initialAltitudeM,
        float lookDistM = 50_000.0f,
        float fovDeg = 60.0f)
    {
        Mode = CameraControlMode.PlanetFlight;
        FovDeg = fovDeg;
        NearPlane = 2.0f;
        FarPlane = 20_000_000.0f;

        _bottomRadiusM = bottomRadiusKm * 1000.0f;
        _planetCenter = new Vector3(0.0f, -_bottomRadiusM, 0.0f);

        Vector3 startPos = new(0.0f, initialAltitudeM, 0.0f);
        PlanetSurfaceFrame aim = PlanetScaleUtils.GetPlanetSurfaceFrame(_planetCenter, _bottomRadiusM, lookDistM, 0.0f, 0.0f);
        Vector3 fwd = Vector3.Normalize(aim.Position - startPos);

        PlanetFlight.Reset(startPos, fwd, _planetCenter, _bottomRadiusM);
        PlanetFlight.Update(0.0f, out Vector3 p, out Vector3 f, out Vector3 u);
        Position = p;
        Forward = f;
        Up = u;
    }

    public void ConfigureSpaceToGroundDescent(float bottomRadiusKm, float fovDeg = 60.0f)
    {
        Mode = CameraControlMode.SpaceToGroundDescent;
        FovDeg = fovDeg;
        NearPlane = 2.0f;
        FarPlane = 20_000_000.0f;

        _bottomRadiusM = bottomRadiusKm * 1000.0f;
        _planetCenter = new Vector3(0.0f, -_bottomRadiusM, 0.0f);
        _descentElapsed = 0.0f;
        DescentActive = true;
        EvaluateDescent(0.0f);
    }

    public void ReplayDescent()
    {
        Mode = CameraControlMode.SpaceToGroundDescent;
        _descentElapsed = 0.0f;
        DescentActive = true;
        EvaluateDescent(0.0f);
    }

    public void SetLookDirectionFromYawPitch(float yawRad, float pitchRad)
    {
        if (Mode == CameraControlMode.Orbit)
        {
            _orbitYaw = yawRad;
            _orbitPitch = Math.Clamp(pitchRad, -1.52f, 1.52f);
            UpdateOrbitVectors();
        }
        else if (Mode == CameraControlMode.FreeFly)
        {
            _flyYaw = yawRad;
            _flyPitch = Math.Clamp(pitchRad, -1.52f, 1.52f);
            float cp = MathF.Cos(_flyPitch);
            Forward = Vector3.Normalize(new Vector3(MathF.Sin(_flyYaw) * cp, MathF.Sin(_flyPitch), -MathF.Cos(_flyYaw) * cp));
        }
    }

    public void SetMode(CameraControlMode newMode)
    {
        if (newMode == Mode) return;
        if (newMode == CameraControlMode.FreeFly)
        {
            ConfigureFreeFly(Position, Position + Forward * 100.0f, FovDeg, NearPlane, FarPlane, FlySpeed);
        }
        else if (newMode == CameraControlMode.Orbit)
        {
            Vector3 target = Position + Forward * MathF.Max(_orbitDistance, 20.0f);
            ConfigureOrbit(Position, target, FovDeg, NearPlane, FarPlane, false);
        }
        else if (newMode == CameraControlMode.PlanetFlight)
        {
            PlanetFlight.Reset(Position, Forward, _planetCenter, _bottomRadiusM);
            Mode = CameraControlMode.PlanetFlight;
        }
    }

    public void OnDrag(float dx, float dy, bool middleOrShiftPan)
    {
        if (Mode == CameraControlMode.SpaceToGroundDescent)
        {
            // Seamless user handoff to PlanetFlightControls on interaction
            PlanetFlight.Reset(Position, Forward, _planetCenter, _bottomRadiusM);
            DescentActive = false;
            Mode = CameraControlMode.PlanetFlight;
        }

        if (Mode == CameraControlMode.PlanetFlight)
        {
            PlanetFlight.OnDrag(dx, dy);
            return;
        }

        if (Mode == CameraControlMode.FreeFly)
        {
            _flyYaw += dx * 0.0035f;
            _flyPitch = Math.Clamp(_flyPitch - dy * 0.0035f, -1.52f, 1.52f);
            float cp = MathF.Cos(_flyPitch);
            Forward = Vector3.Normalize(new Vector3(MathF.Sin(_flyYaw) * cp, MathF.Sin(_flyPitch), -MathF.Cos(_flyYaw) * cp));
            Up = Vector3.UnitY;
            return;
        }

        // Orbit
        if (middleOrShiftPan)
        {
            Vector3 right = Vector3.Normalize(Vector3.Cross(Forward, Up));
            Vector3 camUp = Vector3.Normalize(Vector3.Cross(right, Forward));
            float panScale = _orbitDistance * 0.0015f;
            _orbitTarget += (-right * dx + camUp * dy) * panScale;
        }
        else
        {
            AutoRotate = false;
            _orbitYaw -= dx * 0.0045f;
            _orbitPitch = Math.Clamp(_orbitPitch + dy * 0.0045f, -1.48f, 1.48f);
        }
        UpdateOrbitVectors();
    }

    public void OnWheel(float wheelDeltaY)
    {
        if (Mode == CameraControlMode.SpaceToGroundDescent)
        {
            PlanetFlight.Reset(Position, Forward, _planetCenter, _bottomRadiusM);
            DescentActive = false;
            Mode = CameraControlMode.PlanetFlight;
        }

        if (Mode == CameraControlMode.PlanetFlight)
        {
            PlanetFlight.OnWheel(wheelDeltaY);
            return;
        }

        if (Mode == CameraControlMode.FreeFly)
        {
            FlySpeed = Math.Clamp(FlySpeed * MathF.Pow(1.15f, wheelDeltaY), 1.0f, 50_000.0f);
            return;
        }

        float factor = MathF.Pow(0.88f, wheelDeltaY);
        _orbitDistance = Math.Clamp(_orbitDistance * factor, 0.5f, 150_000.0f);
        UpdateOrbitVectors();
    }

    public void Update(
        float deltaSeconds,
        float moveForward,
        float moveRight,
        float moveUp,
        bool boost,
        SkyConfig? skyConfig = null,
        bool driveDescentExposure = false)
    {
        if (Mode == CameraControlMode.SpaceToGroundDescent)
        {
            _descentElapsed += deltaSeconds;
            float p = Math.Clamp(_descentElapsed / DescentDurationS, 0.0f, 1.0f);
            EvaluateDescent(p);

            if (driveDescentExposure && skyConfig != null)
            {
                skyConfig.ToneMapExposure = ComputeDescentExposure(PlanetAltitudeM);
            }

            if (p >= 1.0f)
            {
                PlanetFlight.Reset(Position, Forward, _planetCenter, _bottomRadiusM);
                DescentActive = false;
                Mode = CameraControlMode.PlanetFlight;
            }
            return;
        }

        if (Mode == CameraControlMode.PlanetFlight)
        {
            PlanetFlight.Update(deltaSeconds, out Vector3 p, out Vector3 f, out Vector3 u);
            Position = p;
            Forward = f;
            Up = u;

            if (driveDescentExposure && skyConfig != null)
            {
                skyConfig.ToneMapExposure = ComputeDescentExposure(PlanetAltitudeM);
            }
            return;
        }

        if (Mode == CameraControlMode.Orbit)
        {
            if (AutoRotate)
            {
                _orbitYaw += AutoRotateSpeed * deltaSeconds;
                UpdateOrbitVectors();
            }

            // Also let keyboard WASD nudge target in Orbit mode
            if (MathF.Abs(moveForward) > 1e-3f || MathF.Abs(moveRight) > 1e-3f || MathF.Abs(moveUp) > 1e-3f)
            {
                Vector3 fwdFlat = Vector3.Normalize(new Vector3(Forward.X, 0.0f, Forward.Z));
                if (fwdFlat.LengthSquared() < 1e-6f) fwdFlat = -Vector3.UnitZ;
                Vector3 right = Vector3.Normalize(Vector3.Cross(fwdFlat, Vector3.UnitY));
                float spd = MathF.Max(4.0f, _orbitDistance * 0.45f) * (boost ? 3.5f : 1.0f) * deltaSeconds;
                _orbitTarget += (fwdFlat * moveForward + right * moveRight + Vector3.UnitY * moveUp) * spd;
                UpdateOrbitVectors();
            }
            return;
        }

        // FreeFly
        Vector3 flyRight = Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));
        float speed = FlySpeed * (boost ? 4.0f : 1.0f) * deltaSeconds;
        Position += (Forward * moveForward + flyRight * moveRight + Vector3.UnitY * moveUp) * speed;
        if (Position.Y < MinFloorY) Position = new Vector3(Position.X, MinFloorY, Position.Z);
    }

    public void SmoothClampAboveSurface(float minHeight, float dt, float maxHeight = 3000.0f)
    {
        float y = Position.Y;
        if (y < minHeight)
        {
            y += (minHeight - y) * MathF.Min(1.0f, dt * 12.0f);
        }
        y = Math.Clamp(y, MinFloorY, maxHeight);
        if (MathF.Abs(y - Position.Y) > 1e-6f)
        {
            Position = new Vector3(Position.X, y, Position.Z);
        }
    }

    public void BuildMatrices(
        float aspectRatio,
        out Matrix4x4 view,
        out Matrix4x4 proj,
        out Matrix4x4 viewProj,
        out Matrix4x4 invProj,
        out Matrix4x4 cameraWorld,
        out Matrix4x4 viewProjNoTrans)
    {
        float near = Mode is CameraControlMode.PlanetFlight or CameraControlMode.SpaceToGroundDescent
            ? Math.Clamp(PlanetAltitudeM * 0.01f, 0.5f, 500.0f)
            : NearPlane;
        float far = Mode is CameraControlMode.PlanetFlight or CameraControlMode.SpaceToGroundDescent
            ? 25_000_000.0f
            : FarPlane;

        view = Matrix4x4.CreateLookAt(Position, Position + Forward, Up);
        proj = Matrix4x4.CreatePerspectiveFieldOfView(
            FovDeg * (MathF.PI / 180.0f),
            MathF.Max(aspectRatio, 0.01f),
            near,
            far);
        proj.M22 = -proj.M22; // Vulkan clip-space Y flip

        viewProj = view * proj;
        Matrix4x4.Invert(proj, out invProj);
        Matrix4x4.Invert(view, out cameraWorld);

        Matrix4x4 viewNoTrans = view;
        viewNoTrans.M41 = 0.0f;
        viewNoTrans.M42 = 0.0f;
        viewNoTrans.M43 = 0.0f;
        viewProjNoTrans = viewNoTrans * proj;
    }

    private void UpdateOrbitVectors()
    {
        float cp = MathF.Cos(_orbitPitch);
        Vector3 offset = new(
            MathF.Sin(_orbitYaw) * cp * _orbitDistance,
            MathF.Sin(_orbitPitch) * _orbitDistance,
            MathF.Cos(_orbitYaw) * cp * _orbitDistance);
        Position = _orbitTarget + offset;
        Forward = Vector3.Normalize(_orbitTarget - Position);
        Up = Vector3.UnitY;
    }

    private void EvaluateDescent(float p)
    {
        float altCurve = (1.0f - MathF.Exp(-DescentEaseK * p)) / (1.0f - MathF.Exp(-DescentEaseK));
        float altM = DescentStartAltM + (DescentEndAltM - DescentStartAltM) * altCurve;

        float lookCurve = p * p * (3.0f - 2.0f * p);
        float pitch = DescentStartPitchRad + (DescentEndPitchRad - DescentStartPitchRad) * lookCurve;
        float yaw = DescentStartYawRad + (DescentEndYawRad - DescentStartYawRad) * lookCurve;

        Up = Vector3.UnitY;
        Vector3 basisFwd = Vector3.UnitZ;
        Vector3 basisRight = Vector3.Normalize(Vector3.Cross(basisFwd, Up));
        float cosPitch = MathF.Cos(pitch);
        Forward = Vector3.Normalize(
            basisFwd * (MathF.Cos(yaw) * cosPitch) +
            basisRight * (MathF.Sin(yaw) * cosPitch) +
            Up * MathF.Sin(pitch));
        Position = new Vector3(0.0f, altM, 0.0f);
    }

    public static float ComputeDescentExposure(float altitudeM)
    {
        float clamped = Math.Clamp(altitudeM, DescentEndAltM, DescentStartAltM);
        float t = (MathF.Log(clamped) - MathF.Log(DescentEndAltM)) / (MathF.Log(DescentStartAltM) - MathF.Log(DescentEndAltM));
        return ExposureAtSurface * MathF.Exp(MathF.Log(ExposureAtSpace / ExposureAtSurface) * t);
    }
}
