using System.Numerics;
using PmndrsSky.Core;
using PmndrsSky.Sky;

namespace PmndrsSky.Demos;

public sealed record SceneObjectInstance(
    SceneMesh Mesh,
    Matrix4x4 Model,
    Vector3 Color,
    float Roughness,
    float Metallic,
    float CheckerScale,
    bool CastShadow,
    bool ReceiveShadow);

public sealed class DemoSceneData
{
    public DemoId Id { get; init; }
    public List<SceneObjectInstance> Objects { get; } = [];
    public List<SceneMesh> CustomMeshes { get; } = [];

    public bool RenderSkyDome { get; set; } = true;
    public bool UseGroundedSkybox { get; set; }
    public float GroundedHeight { get; set; } = 4.0f;
    public float GroundedRadius { get; set; } = 200.0f;
    public bool GroundedReflective { get; set; }

    public LutViewKind LutViewer { get; set; } = LutViewKind.None;
    public int LutSliceIndex { get; set; } = 8;
    public float LutGain { get; set; } = 1.0f;

    public bool AutoPlayTime { get; set; }
    public float TimeSpeedHoursPerSec { get; set; } = 0.8f;
    public bool DriveDescentExposure { get; set; }
    public bool MoonCastsShadow { get; set; }

    public bool CastShadows { get; set; } = true;
    public Vector3 ShadowTarget { get; set; } = Vector3.Zero;
    public float ShadowVolumeHalfExtent { get; set; } = 250.0f;
    public float ShadowVolumeFar { get; set; } = 1200.0f;
    public WebGpuAtmosphereConfig? WebGpuConfig { get; set; }
    public YiskySkyConfig? YiskyConfig { get; set; }

    public void DisposeCustomMeshes()
    {
        foreach (var mesh in CustomMeshes)
            mesh.Dispose();
        CustomMeshes.Clear();
    }
}

public static class DemoScenes
{
    public static DemoSceneData Build(
        DemoId id,
        SceneAssets assets,
        SkySystem sky,
        OrbitFlyCamera camera)
    {
        var scene = new DemoSceneData { Id = id };

        // Reset shared baseline defaults before applying per-demo configuration
        var cfg = sky.Config;
        sky.SetPreset(SkyPresetKind.Earth);
        sky.SetQuality(SkyQuality.Medium);
        sky.SetGradePreset(SkyGradePreset.None);

        cfg.Exposure = 40.0f;
        cfg.Turbidity = 1.0f;
        sky.ApplyTurbidity();
        cfg.MirrorBelowHorizon = true;
        cfg.ManualSun = false;
        cfg.TimeOfDay = 16.5f;
        cfg.Latitude = 37.7f;
        cfg.DayOfYear = 172.0f;
        cfg.NorthHeadingDeg = 0.0f;
        cfg.SunColor = Vector3.One;
        cfg.SkyLuminanceFactor = Vector3.One;
        cfg.SunDiscVisible = true;
        cfg.SunDiscIntensity = 6.0f;
        cfg.SunLightIntensity = 1.0f;

        cfg.MoonEnabled = true;
        cfg.MoonFollowSun = true;
        cfg.MoonPhase = 0.35f;
        cfg.MoonPhaseShading = true;
        cfg.MoonDaylightFade = true;
        cfg.MoonDiscAngularDiameterDeg = 0.52f;
        cfg.MoonDiscIntensity = 1.5f;
        cfg.MoonLightIntensity = 0.25f;

        cfg.StarsEnabled = true;
        cfg.StarIntensity = 1.0f;
        cfg.StarSize = 0.7f;
        cfg.StarMagContrast = 0.75f;
        cfg.StarContrast = 40.0f;
        cfg.StarTwinkle = 0.25f;
        cfg.MilkyWayIntensity = 0.6f;
        cfg.MilkyWayContrast = 2.5f;

        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.HazeStrength = 1.0f;
        cfg.HazePolicy = HazePolicy.Auto;
        cfg.ApDistanceScale = 1.0f;
        cfg.HazeAltStartKm = 50.0f;
        cfg.HazeAltEndKm = 100.0f;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 250.0f;
        cfg.ShadowMarchSteps = 24;

        cfg.ToneMapper = ToneMapperMode.AcesFilmic;
        cfg.ToneMapExposure = 0.5f;
        cfg.DitherStrength = 1.0f;

        switch (id)
        {
            case DemoId.BakedSpheres:
                BuildBakedSpheres(scene, assets, sky, camera);
                break;
            case DemoId.AerialPerspectiveTerrain:
                BuildAerialPerspectiveTerrain(scene, assets, sky, camera);
                break;
            case DemoId.LiveSky:
                BuildLiveSky(scene, assets, sky, camera);
                break;
            case DemoId.PlanetScale:
                BuildPlanetScale(scene, assets, sky, camera);
                break;
            case DemoId.SpaceToGround:
                BuildSpaceToGround(scene, assets, sky, camera);
                break;
            case DemoId.NightSky:
                BuildNightSky(scene, assets, sky, camera);
                break;
            case DemoId.GroundedSkybox:
                BuildGroundedSkybox(scene, assets, sky, camera);
                break;
            case DemoId.ShadowedHaze:
                BuildShadowedHaze(scene, assets, sky, camera);
                break;
            case DemoId.SkyHeightFog:
                BuildSkyHeightFog(scene, assets, sky, camera);
                break;
            case DemoId.GhibliGrade:
                BuildGhibliGrade(scene, assets, sky, camera);
                break;
            case DemoId.CityParis:
                BuildCityParis(scene, assets, sky, camera);
                break;
            case DemoId.FujiSagamiBay:
                BuildFujiSagamiBay(scene, assets, sky, camera);
                break;
            case DemoId.LutTransmittance:
                BuildLutViewer(scene, sky, camera, LutViewKind.Transmittance);
                break;
            case DemoId.LutMultiScatter:
                BuildLutViewer(scene, sky, camera, LutViewKind.MultiScatter);
                break;
            case DemoId.LutSkyView:
                BuildLutViewer(scene, sky, camera, LutViewKind.SkyView);
                break;
            case DemoId.LutAerialPerspective:
                BuildLutViewer(scene, sky, camera, LutViewKind.AerialPerspectiveRgb);
                break;
            case DemoId.HtmlWaterEffect:
                BuildHtmlWaterEffect(scene, camera);
                break;
            case DemoId.WebGpuAtmosphere:
                BuildWebGpuAtmosphere(scene, assets, sky, camera);
                break;
            case DemoId.YiskyHillaireSky:
                BuildYiskyHillaireSky(scene, assets, sky, camera);
                break;
        }

        sky.MarkAtmosDirty();
        sky.MarkSunDirty();
        sky.MarkCubeDirty();
        return scene;
    }

    // -------------------------------------------------------------------------
    // 01/02/C1/React: Baked Sky & Reference PBR Spheres
    // -------------------------------------------------------------------------
    private static void BuildBakedSpheres(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 16.5f;
        cfg.Turbidity = 1.2f;
        sky.ApplyTurbidity();
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 180.0f;

        Add(scene, assets.PlaneMesh, ScaleTrans(400.0f, 1.0f, 400.0f, 0.0f, 0.0f, 0.0f),
            new(0.24f, 0.25f, 0.27f), 0.92f, 0.0f, 0.25f, false, true);

        // Mirror metal sphere (tests raw SkyCube/PMREM mip 0)
        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, -3.5f, 1.6f, 0.0f),
            new(0.95f, 0.95f, 0.96f), 0.03f, 1.0f, 0.0f, true, true);

        // Semi-rough gold/metal PBR sphere (tests PMREM mip interpolation)
        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, 0.0f, 1.6f, 0.0f),
            new(0.92f, 0.72f, 0.42f), 0.35f, 1.0f, 0.0f, true, true);

        // Dielectric matte clay sphere (tests PMREM irradiance + directional sun/shadows)
        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, 3.5f, 1.6f, 0.0f),
            new(0.75f, 0.73f, 0.70f), 0.85f, 0.0f, 0.0f, true, true);

        // Architectural pillars framing volumetric light shafts
        for (int i = 0; i < 4; i++)
        {
            float x = -9.0f + i * 6.0f;
            Add(scene, assets.BoxMesh, ScaleTrans(1.2f, 12.0f, 1.2f, x, 6.0f, -12.0f),
                new(0.55f, 0.56f, 0.58f), 0.7f, 0.08f, 0.0f, true, true);
        }

        scene.ShadowVolumeHalfExtent = 45.0f;
        scene.ShadowVolumeFar = 200.0f;
        camera.ConfigureOrbit(new Vector3(0.0f, 3.2f, 12.5f), new Vector3(0.0f, 1.6f, -1.0f), 55.0f, 0.2f, 200_000.0f);
    }

    // -------------------------------------------------------------------------
    // 03/C2: Aerial-Perspective Terrain Cones stepping 1.5km..50km
    // -------------------------------------------------------------------------
    private static void BuildAerialPerspectiveTerrain(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 17.3f;
        cfg.Turbidity = 1.6f;
        sky.ApplyTurbidity();
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.HazeStrength = 1.0f;
        cfg.ShadowedHazeShafts = false;

        Add(scene, assets.PlaneMesh, ScaleTrans(90_000.0f, 1.0f, 90_000.0f, 0.0f, 0.0f, 0.0f),
            new(0.18f, 0.21f, 0.16f), 0.95f, 0.0f, 0.0f, false, true);

        // Stepping terrain cones from 1.5 km out to 50 km
        float[] distances = [1500, 3200, 5800, 9500, 14500, 21000, 30000, 40000, 50000];
        for (int i = 0; i < distances.Length; i++)
        {
            float d = distances[i];
            float lateral = ((i % 2 == 0) ? -1.0f : 1.0f) * (250.0f + i * 380.0f);
            float h = 160.0f + i * 185.0f;
            float r = 450.0f + i * 320.0f;
            Add(scene, assets.ConeMesh, ScaleTrans(r, h, r, lateral, h * 0.5f - 8.0f, -d),
                new(0.28f, 0.30f, 0.26f), 0.96f, 0.0f, 0.0f, true, true);

            // Offset secondary ridges
            float lat2 = -lateral * 1.45f;
            Add(scene, assets.ConeMesh, ScaleTrans(r * 1.25f, h * 0.82f, r * 1.25f, lat2, h * 0.41f - 8.0f, -d - 700.0f),
                new(0.24f, 0.27f, 0.25f), 0.96f, 0.0f, 0.0f, true, true);
        }

        scene.ShadowVolumeHalfExtent = 400.0f;
        scene.ShadowVolumeFar = 2500.0f;
        camera.ConfigureOrbit(new Vector3(0.0f, 65.0f, 150.0f), new Vector3(0.0f, 45.0f, -2500.0f), 60.0f, 1.0f, 180_000.0f);
    }

    // -------------------------------------------------------------------------
    // 04: Live Sky Continuous Cycle
    // -------------------------------------------------------------------------
    private static void BuildLiveSky(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        BuildBakedSpheres(scene, assets, sky, camera);
        sky.Config.TimeOfDay = 15.2f;
        scene.AutoPlayTime = true;
        scene.TimeSpeedHoursPerSec = 0.85f;
    }

    // -------------------------------------------------------------------------
    // 05/C3: Planet-Scale + Surface Patch + PlanetFlightControls (25m..500km)
    // -------------------------------------------------------------------------
    private static void BuildPlanetScale(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 16.8f;
        cfg.MirrorBelowHorizon = false;
        cfg.ShadowedHazeShafts = false;
        cfg.HazePolicy = HazePolicy.Auto;
        cfg.ApDistanceScale = 1.0f;
        cfg.ToneMapExposure = 0.45f;

        float bottomRadiusKm = sky.Atmosphere.BottomRadius;
        float bottomRadiusM = bottomRadiusKm * 1000.0f;
        assets.EnsurePlanetRadius(bottomRadiusKm);
        Vector3 planetCenter = new(0.0f, -bottomRadiusM, 0.0f);

        // Curved planet shell + local high-res cap
        Add(scene, assets.PlanetGroundMesh, Matrix4x4.Identity,
            new(0.14f, 0.17f, 0.14f), 0.95f, 0.0f, 0.0f, false, true);
        Add(scene, assets.PlanetPatchMesh, Matrix4x4.CreateTranslation(0.0f, 2.0f, 0.0f),
            new(0.20f, 0.24f, 0.18f), 0.90f, 0.0f, 0.002f, false, true);

        // Surface landmarks along bearing 0 (+Z) matching PlaceOnPlanetSurfaceMatrix
        float[] markerDistM = [1800, 4500, 9000, 15000, 24000, 40000, 65000, 100000];
        for (int i = 0; i < markerDistM.Length; i++)
        {
            float d = markerDistM[i];
            float height = 120.0f + i * 160.0f;
            float width = 90.0f + i * 70.0f;
            Matrix4x4 pillarM = PlanetScaleUtils.PlaceOnPlanetSurfaceMatrix(
                planetCenter, bottomRadiusM, d, (i % 2 == 0 ? 0.02f : -0.02f) * (i + 1),
                new Vector3(width, height, width), height * 0.5f);
            Add(scene, assets.BoxMesh, pillarM, new(0.76f, 0.72f, 0.66f), 0.65f, 0.1f, 0.0f, true, true);

            Matrix4x4 peakM = PlanetScaleUtils.PlaceOnPlanetSurfaceMatrix(
                planetCenter, bottomRadiusM, d + 1200.0f, (i % 2 == 0 ? -0.08f : 0.08f),
                new Vector3(width * 5.0f, height * 2.2f, width * 5.0f), height * 1.1f);
            Add(scene, assets.ConeMesh, peakM, new(0.30f, 0.34f, 0.28f), 0.94f, 0.0f, 0.0f, true, true);
        }

        scene.CastShadows = false;
        camera.ConfigurePlanetFlight(bottomRadiusKm, 350.0f, 50_000.0f, 60.0f);
    }

    // -------------------------------------------------------------------------
    // 07: Space-to-Ground Cinematic Descent (400km -> 300m + log-lerp exposure)
    // -------------------------------------------------------------------------
    private static void BuildSpaceToGround(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        BuildPlanetScale(scene, assets, sky, camera);

        var cfg = sky.Config;
        cfg.ManualSun = true;
        cfg.ManualElevationDeg = 10.0f;
        cfg.ManualAzimuthDeg = 180.0f; // Ahead (+Z) grazing curved planet limb
        cfg.ToneMapExposure = 0.15f;

        scene.DriveDescentExposure = true;
        camera.ConfigureSpaceToGroundDescent(sky.Atmosphere.BottomRadius, 60.0f);
    }

    // -------------------------------------------------------------------------
    // 14: Night Sky (Moonlight Shadows + 40 Ridges + Trees/Rocks + Stars + Milky Way)
    // -------------------------------------------------------------------------
    private static void BuildNightSky(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 0.0f; // Midnight
        cfg.DayOfYear = 196.0f;
        cfg.Latitude = 38.0f;
        cfg.NorthHeadingDeg = 0.0f;
        cfg.Exposure = 40.0f;
        cfg.PostMode = PostProcessMode.None; // Pure night stars & Milky Way clarity
        cfg.ToneMapper = ToneMapperMode.AcesFilmic;
        cfg.ToneMapExposure = 1.0f;

        cfg.StarsEnabled = true;
        cfg.StarIntensity = 1.0f;
        cfg.StarSize = 0.7f;
        cfg.StarTwinkle = 0.25f;
        cfg.StarContrast = 40.0f;
        cfg.StarMagContrast = 0.75f;
        cfg.MilkyWayIntensity = 0.35f;
        cfg.MilkyWayContrast = 12.0f;

        cfg.MoonEnabled = true;
        cfg.MoonFollowSun = true;
        cfg.MoonPhase = 0.5f;
        cfg.MoonPhaseShading = true;
        cfg.MoonDiscAngularDiameterDeg = 1.2f;
        cfg.MoonDiscIntensity = 2.0f;
        cfg.MoonLightIntensity = 1.2f;

        sky.SetGradePreset(SkyGradePreset.BlueNight);

        // Large dark ground (linear converted from sRGB #48534e)
        Vector3 groundCol = SkyGrade.HexToLinear("#48534e");
        Vector3 ridgeCol = SkyGrade.HexToLinear("#616d65");
        Vector3 stoneCol = SkyGrade.HexToLinear("#9b9b89");
        Vector3 leafCol = SkyGrade.HexToLinear("#7c977e");
        Vector3 trunkCol = SkyGrade.HexToLinear("#6f5941");

        Add(scene, assets.PlaneMesh, ScaleTrans(30_000.0f, 1.0f, 30_000.0f, 0.0f, 0.0f, 0.0f),
            groundCol, 0.95f, 0.0f, 0.0f, false, true);

        // 40 distant mountain ridges around horizon (5..13 km)
        for (int i = 0; i < 40; i++)
        {
            float a = (i / 40.0f) * MathF.PI * 2.0f + MathF.Sin(i * 12.9898f) * 0.05f;
            float dist = 5000.0f + ((i * 37) % 9) * 900.0f;
            float h = 280.0f + ((i * 53) % 11) * 70.0f;
            float r = 1800.0f + ((i * 17) % 5) * 300.0f;
            Add(scene, assets.ConeMesh,
                ScaleTrans(r, h, 1800.0f, MathF.Sin(a) * dist, h * 0.5f - 10.0f, MathF.Cos(a) * dist),
                ridgeCol, 1.0f, 0.0f, 0.0f, false, false);
        }

        // Foreground rocks & pine trees casting moonlit shadows
        (float x, float z)[] props = [(-16, -35), (-6, -55), (9, -45), (18, -65)];
        foreach (var (px, pz) in props)
        {
            Add(scene, assets.DodecahedronMesh, ScaleTrans(2.8f * 1.4f, 2.8f * 0.8f, 2.8f, px + 3.0f, 1.5f, pz + 5.0f),
                stoneCol, 0.95f, 0.0f, 0.0f, true, true);
            Add(scene, assets.CylinderMesh, ScaleTrans(0.45f, 7.0f, 0.45f, px, 3.5f, pz),
                trunkCol, 1.0f, 0.0f, 0.0f, true, true);
            Add(scene, assets.ConeMesh, ScaleTrans(3.2f, 9.0f, 3.2f, px, 8.0f, pz),
                leafCol, 1.0f, 0.0f, 0.0f, true, true);
        }

        scene.MoonCastsShadow = true;
        scene.ShadowTarget = new Vector3(0.0f, 4.0f, -45.0f);
        scene.ShadowVolumeHalfExtent = 60.0f;
        scene.ShadowVolumeFar = 220.0f;
        camera.ConfigureOrbit(new Vector3(0.0f, 4.0f, 10.0f), new Vector3(0.0f, 6.0f, -45.0f), 60.0f, 0.5f, 200_000.0f);
    }

    // -------------------------------------------------------------------------
    // 15: Grounded Skybox + Reference Matte/Mirror/Rough Spheres & Post
    // -------------------------------------------------------------------------
    private static void BuildGroundedSkybox(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 16.0f;
        cfg.Latitude = 37.7f;
        cfg.PostMode = PostProcessMode.None;
        cfg.MirrorBelowHorizon = false;
        cfg.ShadowedHazeShafts = false;
        cfg.ToneMapper = ToneMapperMode.AcesFilmic;
        cfg.ToneMapExposure = 0.5f;

        scene.RenderSkyDome = false;
        scene.UseGroundedSkybox = true;
        scene.GroundedHeight = 4.0f;
        scene.GroundedRadius = 200.0f;
        scene.GroundedReflective = false;
        scene.CastShadows = false;

        // Matte dielectric
        Add(scene, assets.SphereMesh, ScaleTrans(1.0f, 1.0f, 1.0f, -3.0f, 1.0f, 0.0f),
            new(0.8f, 0.8f, 0.8f), 0.95f, 0.0f, 0.0f, false, false);
        // Mirror
        Add(scene, assets.SphereMesh, ScaleTrans(1.0f, 1.0f, 1.0f, 0.0f, 1.0f, 0.0f),
            new(1.0f, 1.0f, 1.0f), 0.02f, 1.0f, 0.0f, false, false);
        // PBR rough metal
        Add(scene, assets.SphereMesh, ScaleTrans(1.0f, 1.0f, 1.0f, 3.0f, 1.0f, 0.0f),
            new(1.0f, 1.0f, 1.0f), 0.40f, 1.0f, 0.0f, false, false);
        // Parallax post
        Add(scene, assets.BoxMesh, ScaleTrans(0.2f, 3.0f, 0.2f, 6.0f, 1.5f, -3.0f),
            new(0.14f, 0.14f, 0.14f), 0.70f, 0.0f, 0.0f, false, false);

        camera.ConfigureOrbit(new Vector3(6.0f, 3.0f, 10.0f), new Vector3(0.0f, 1.0f, 0.0f), 60.0f, 0.1f, 4000.0f);
    }

    // -------------------------------------------------------------------------
    // 22: Shadowed Haze (1km Monolith Sphere + Towers + Volumetric Light Shafts)
    // -------------------------------------------------------------------------
    private static void BuildShadowedHaze(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.ManualSun = true;
        cfg.ManualElevationDeg = 15.5f;
        cfg.ManualAzimuthDeg = 98.0f;
        cfg.Exposure = 40.0f;
        cfg.SunLightIntensity = 1.2f;
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 18_000.0f;
        cfg.ShadowMarchSteps = 32;
        cfg.ToneMapper = ToneMapperMode.AgX;
        cfg.ToneMapExposure = 0.35f;

        Add(scene, assets.PlaneMesh, ScaleTrans(200_000.0f, 1.0f, 200_000.0f, 0.0f, 0.0f, 0.0f),
            new(0.0f, 0.0f, 0.04f), 0.96f, 0.0f, 0.0f, false, true);

        // 1 km stone sphere
        Add(scene, assets.SphereMesh, ScaleTrans(1000.0f, 1000.0f, 1000.0f, 0.0f, 1000.0f, 0.0f),
            new(0.8f, 0.8f, 0.8f), 0.95f, 0.0f, 0.0f, true, true);

        // Monolithic tower row
        (float x, float z, float w, float h)[] towers =
        [
            (-2600, 1400, 160, 1700),
            (-1900, -1600, 120, 2300),
            (-3200, -300, 140, 1300),
            (-1700, 2600, 110, 1500),
        ];
        foreach (var (tx, tz, tw, th) in towers)
        {
            Add(scene, assets.BoxMesh, ScaleTrans(tw, th, tw, tx, th * 0.5f, tz),
                new(0.8f, 0.8f, 0.8f), 0.95f, 0.0f, 0.0f, true, true);
        }

        scene.ShadowTarget = new Vector3(1500.0f, 800.0f, 0.0f);
        scene.ShadowVolumeHalfExtent = 6000.0f;
        scene.ShadowVolumeFar = 28_000.0f;
        camera.ConfigureOrbit(new Vector3(8200.0f, 700.0f, 1800.0f), new Vector3(0.0f, 950.0f, 0.0f), 50.0f, 10.0f, 200_000.0f);
    }

    // -------------------------------------------------------------------------
    // 24: Sky-Coloured Analytic Height Fog
    // -------------------------------------------------------------------------
    private static void BuildSkyHeightFog(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        BuildAerialPerspectiveTerrain(scene, assets, sky, camera);

        var cfg = sky.Config;
        cfg.TimeOfDay = 17.5f;
        cfg.DayOfYear = 196.0f;
        cfg.Latitude = 38.0f;
        cfg.PostMode = PostProcessMode.HeightFog;
        cfg.FogDensity = 0.65f;
        cfg.FogHeightFalloffM = 140.0f;
        cfg.FogBaseHeightM = 0.0f;
        cfg.FogMaxOpacity = 0.95f;
        cfg.FogNightBlur = 0.4f;
        cfg.ToneMapExposure = 0.5f;

        camera.ConfigureOrbit(new Vector3(0.0f, 600.0f, 400.0f), new Vector3(0.0f, 40.0f, -2500.0f), 60.0f, 1.0f, 120_000.0f);
    }

    // -------------------------------------------------------------------------
    // 25/C6: Ghibli Countryside + Stylized SkyGrade (Hills, Cottage, Camphor Tree)
    // -------------------------------------------------------------------------
    private static void BuildGhibliGrade(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.TimeOfDay = 9.5f;
        cfg.Latitude = 37.7f;
        cfg.Exposure = 40.0f;
        cfg.ToneMapper = ToneMapperMode.Neutral;
        cfg.ToneMapExposure = 0.5f;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 300.0f;
        sky.SetGradePreset(SkyGradePreset.Storybook);

        // Rolling green countryside heightfield
        float TerrainH(float x, float z)
        {
            float baseUndulation = MathF.Sin(x * 0.015f) * MathF.Cos(z * 0.015f) * 3.5f;
            float hillBack = MathF.Max(0.0f, (-z - 35.0f) * 0.06f) * (1.0f + 0.3f * MathF.Sin(x * 0.03f));
            float mound = 6.0f * MathF.Exp(-((x + 14.0f) * (x + 14.0f) + (z + 45.0f) * (z + 45.0f)) / 700.0f);
            float centerFlat = MathF.Exp(-(x * x + (z + 25.0f) * (z + 25.0f)) / 420.0f);
            return (baseUndulation + hillBack + mound) * (1.0f - centerFlat * 0.85f);
        }

        var terrainMesh = assets.CreateHeightField(-450.0f, 450.0f, -650.0f, 150.0f, 120, 120, TerrainH);
        scene.CustomMeshes.Add(terrainMesh);
        Add(scene, terrainMesh, Matrix4x4.Identity, SkyGrade.HexToLinear("#578842"), 0.94f, 0.0f, 0.0f, false, true);

        // Country cottage (walls, terracotta gable roof layers, door, chimney)
        float cy = TerrainH(14.0f, -38.0f);
        Vector3 wallCol = SkyGrade.HexToLinear("#efe3cc");
        Vector3 roofCol = SkyGrade.HexToLinear("#c45c3e");
        Vector3 woodCol = SkyGrade.HexToLinear("#6d4c34");

        Add(scene, assets.BoxMesh, ScaleTrans(7.0f, 4.2f, 5.4f, 14.0f, cy + 2.1f, -38.0f), wallCol, 0.88f, 0.0f, 0.0f, true, true);
        Add(scene, assets.ConeMesh, ScaleTrans(6.0f, 3.2f, 5.2f, 14.0f, cy + 5.7f, -38.0f), roofCol, 0.82f, 0.0f, 0.0f, true, true);
        Add(scene, assets.BoxMesh, ScaleTrans(1.0f, 2.4f, 1.0f, 16.2f, cy + 5.5f, -37.0f), wallCol, 0.90f, 0.0f, 0.0f, true, true);
        Add(scene, assets.BoxMesh, ScaleTrans(1.3f, 2.2f, 0.25f, 13.0f, cy + 1.1f, -35.2f), woodCol, 0.80f, 0.0f, 0.0f, true, true);

        // Hero camphor tree (trunk + clustered volumetric leaf spheres)
        float ty = TerrainH(-10.0f, -34.0f);
        Vector3 barkCol = SkyGrade.HexToLinear("#564032");
        Vector3 canopyDark = SkyGrade.HexToLinear("#356a33");
        Vector3 canopyLit = SkyGrade.HexToLinear("#5ea344");

        Add(scene, assets.CylinderMesh, ScaleTrans(1.35f, 9.0f, 1.35f, -10.0f, ty + 4.5f, -34.0f), barkCol, 0.95f, 0.0f, 0.0f, true, true);
        (float ox, float oy, float oz, float rad, bool lit)[] crowns =
        [
            (0.0f, 10.5f, 0.0f, 5.8f, false),
            (-3.8f, 9.2f, 2.2f, 4.2f, true),
            (3.9f, 9.5f, -1.6f, 4.4f, true),
            (0.6f, 13.4f, 1.2f, 3.8f, true),
            (-2.0f, 8.2f, -3.5f, 3.9f, false),
        ];
        foreach (var (ox, oy, oz, rad, lit) in crowns)
        {
            Add(scene, assets.SphereMesh, ScaleTrans(rad, rad * 0.84f, rad, -10.0f + ox, ty + oy, -34.0f + oz),
                lit ? canopyLit : canopyDark, 0.88f, 0.0f, 0.0f, true, true);
        }

        // Distant hillside trees
        for (int i = 0; i < 24; i++)
        {
            float px = -140.0f + ((i * 53) % 280);
            float pz = -60.0f - ((i * 31) % 210);
            float py = TerrainH(px, pz);
            float s = 0.7f + ((i * 19) % 10) * 0.08f;
            Add(scene, assets.CylinderMesh, ScaleTrans(0.4f * s, 3.5f * s, 0.4f * s, px, py + 1.75f * s, pz), barkCol, 0.95f, 0.0f, 0.0f, true, true);
            Add(scene, assets.SphereMesh, ScaleTrans(2.4f * s, 2.2f * s, 2.4f * s, px, py + 4.6f * s, pz),
                (i % 2 == 0) ? canopyLit : canopyDark, 0.90f, 0.0f, 0.0f, true, true);
        }

        scene.ShadowTarget = new Vector3(0.0f, 3.0f, -36.0f);
        scene.ShadowVolumeHalfExtent = 90.0f;
        scene.ShadowVolumeFar = 360.0f;
        camera.ConfigureOrbit(new Vector3(4.0f, 5.0f, 12.0f), new Vector3(0.0f, 6.0f, -36.0f), 56.0f, 0.3f, 50_000.0f);
    }

    // -------------------------------------------------------------------------
    // C4: Paris City Scale (WORLD_SCALE = 5m/unit -> ~2km span & 330m tower)
    // -------------------------------------------------------------------------
    private static void BuildCityParis(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        const float worldScale = 5.0f;
        var cfg = sky.Config;
        cfg.TimeOfDay = 19.5f; // Golden hour over Paris in late June
        cfg.Latitude = 48.8566f;
        cfg.DayOfYear = 176.0f;
        cfg.Exposure = 40.0f;
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 1600.0f;
        cfg.ToneMapper = ToneMapperMode.AcesFilmic;
        cfg.ToneMapExposure = 0.5f;

        Add(scene, assets.PlaneMesh, ScaleTrans(12_000.0f, 1.0f, 12_000.0f, 0.0f, 0.0f, 0.0f),
            new(0.22f, 0.22f, 0.24f), 0.90f, 0.0f, 0.04f, false, true);

        // Stepped lattice tower in plaza center (reaching ~330m)
        Vector3 ironCol = new(0.26f, 0.24f, 0.23f);
        float[] tierY = [0, 58, 125, 276];
        float[] tierW = [42, 26, 12, 4.5f];
        for (int legX = -1; legX <= 1; legX += 2)
        {
            for (int legZ = -1; legZ <= 1; legZ += 2)
            {
                Add(scene, assets.BoxMesh,
                    ScaleTrans(8.5f, 65.0f, 8.5f, legX * 26.0f, 32.5f, legZ * 26.0f),
                    ironCol, 0.55f, 0.7f, 0.0f, true, true);
            }
        }
        Add(scene, assets.BoxMesh, ScaleTrans(52.0f, 12.0f, 52.0f, 0.0f, 64.0f, 0.0f), ironCol, 0.55f, 0.7f, 0.0f, true, true);
        Add(scene, assets.BoxMesh, ScaleTrans(30.0f, 65.0f, 30.0f, 0.0f, 96.0f, 0.0f), ironCol, 0.55f, 0.7f, 0.0f, true, true);
        Add(scene, assets.ConeMesh, ScaleTrans(18.0f, 190.0f, 18.0f, 0.0f, 220.0f, 0.0f), ironCol, 0.45f, 0.8f, 0.0f, true, true);
        Add(scene, assets.CylinderMesh, ScaleTrans(1.6f, 45.0f, 1.6f, 0.0f, 315.0f, 0.0f), ironCol, 0.4f, 0.9f, 0.0f, true, true);
        _ = tierY; _ = tierW;

        // Deterministic PRNG city blocks (Haussmann mid-rise carpet + outer skyline high-rises)
        uint seed = 0x9e3779b9u;
        float Rand()
        {
            seed += 0x6d2b79f5u;
            uint t = seed;
            t = (t ^ (t >> 15)) * (t | 1u);
            t ^= t + (t ^ (t >> 7)) * (t | 61u);
            return ((t ^ (t >> 14)) >> 0) / 4294967296.0f;
        }

        const float innerR = 12.0f;
        const float outerR = 340.0f;
        float highRiseStart = innerR + (outerR - innerR) * 0.55f;

        // Outer high-rises
        for (int n = 0; n < 180; n++)
        {
            float angle = Rand() * MathF.PI * 2.0f;
            float r = highRiseStart + MathF.Sqrt(Rand()) * (outerR - highRiseStart);
            float df = (r - innerR) / (outerR - innerR);
            float scale = 1.0f + 1.4f * df;
            float w = (2.0f + 6.5f * Rand()) * scale * worldScale;
            float d = (2.0f + 6.5f * Rand()) * scale * worldScale;
            float h = (10.0f + 20.0f * MathF.Pow(Rand(), 1.2f)) * (0.8f + 0.8f * df) * worldScale;
            float rot = Rand() * MathF.PI * 2.0f;
            Matrix4x4 m = Matrix4x4.CreateScale(w, h, d) * Matrix4x4.CreateRotationY(rot) *
                          Matrix4x4.CreateTranslation(MathF.Cos(angle) * r * worldScale, h * 0.5f, MathF.Sin(angle) * r * worldScale);
            float tint = 0.62f + 0.25f * Rand();
            Add(scene, assets.BoxMesh, m, new(tint, tint * 0.97f, tint * 0.92f), 0.85f, 0.1f, 0.0f, true, true);
        }

        // Haussmann block carpet
        for (int n = 0; n < 750; n++)
        {
            float angle = Rand() * MathF.PI * 2.0f;
            float r = innerR + MathF.Pow(Rand(), 0.85f) * (outerR - innerR);
            float w = (2.5f + 4.5f * Rand()) * worldScale;
            float d = (2.5f + 4.5f * Rand()) * worldScale;
            float h = (3.5f + 4.5f * Rand()) * worldScale;
            float rot = angle + (Rand() - 0.5f) * 0.4f;
            Matrix4x4 m = Matrix4x4.CreateScale(w, h, d) * Matrix4x4.CreateRotationY(rot) *
                          Matrix4x4.CreateTranslation(MathF.Cos(angle) * r * worldScale, h * 0.5f, MathF.Sin(angle) * r * worldScale);
            float tint = 0.68f + 0.18f * Rand();
            Add(scene, assets.BoxMesh, m, new(tint * 1.02f, tint * 0.96f, tint * 0.86f), 0.88f, 0.05f, 0.0f, true, true);
        }

        scene.ShadowTarget = new Vector3(0.0f, 40.0f, 0.0f);
        scene.ShadowVolumeHalfExtent = 950.0f;
        scene.ShadowVolumeFar = 3200.0f;
        camera.ConfigureOrbit(new Vector3(900.0f, 225.0f, 900.0f), new Vector3(0.0f, 165.0f, 0.0f), 55.0f, 2.0f, 60_000.0f, autoRotate: true, autoRotateSpeed: 0.06f);
    }

    // -------------------------------------------------------------------------
    // Fuji: Sagami Bay Water Plane + Mt. Fuji Cone + 3 Ridges + Enoshima
    // -------------------------------------------------------------------------
    private static void BuildFujiSagamiBay(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        var cfg = sky.Config;
        cfg.ManualSun = true;
        cfg.ManualElevationDeg = -1.5f;
        cfg.ManualAzimuthDeg = 256.0f;
        cfg.Exposure = 24.0f;
        cfg.Turbidity = 2.2f;
        sky.ApplyTurbidity();
        cfg.SunDiscIntensity = 30.0f;
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.HazeStrength = 0.7f;
        cfg.ShadowedHazeShafts = false;
        cfg.StarsEnabled = true;
        cfg.ToneMapper = ToneMapperMode.AcesFilmic;
        cfg.ToneMapExposure = 1.0f;

        // Sagami Bay water surface (specular dark teal reflecting dusk sky & sunset)
        Add(scene, assets.PlaneMesh, ScaleTrans(95_000.0f, 1.0f, 95_000.0f, 0.0f, 0.0f, -45_000.0f),
            SkyGrade.HexToLinear("#243c3b"), 0.06f, 0.25f, 0.0f, false, false);

        // Mt. Fuji volcanic cone heightfield at z = -60 km (3760 m peak)
        var fujiMesh = assets.CreateHeightField(-18_000, 18_000, -76_000, -44_000, 180, 100, (x, z) =>
        {
            float dz = (z + 60_000.0f) * 1.12f;
            float angle = MathF.Atan2(dz, x);
            float r = MathF.Sqrt(x * x * (x < 0 ? 0.96f : 1.05f) + dz * dz);
            float warped = r * (1.0f + 0.017f * MathF.Sin(angle * 9.0f) + 0.008f * MathF.Sin(angle * 17.0f + 1.2f));
            float crater = 450.0f + 55.0f * MathF.Sin(angle * 5.0f) + 40.0f * MathF.Sin(angle * 9.0f);
            float t = MathF.Max(0.0f, (warped - crater) / 15_400.0f);
            float h = 3760.0f * MathF.Pow(MathF.Max(0.0f, 1.0f - t), 1.85f);
            if (r < crater) h = 3760.0f - 28.0f * (1.0f - r / crater) + 8.0f * MathF.Sin(angle * 5.0f);
            h += MathF.Sin(angle * 31.0f + r * 0.00012f) * MathF.Min(32.0f, r * 0.007f) * MathF.Max(0.0f, 1.0f - t);
            return MathF.Max(-30.0f, h - 8.0f);
        });
        scene.CustomMeshes.Add(fujiMesh);
        Add(scene, fujiMesh, Matrix4x4.Identity, SkyGrade.HexToLinear("#38424a"), 0.96f, 0.0f, 0.0f, false, false);

        // Three overlapping Tanzawa/Hakone/Oiso coastal mountain ranges
        (float z, float h, float phase, string hex)[] ranges =
        [
            (-30_200f, 1150f, 1.4f, "#56616a"),
            (-18_800f, 530f, 5.4f, "#37464c"),
            (-8_800f, 145f, 3.1f, "#243738"),
        ];
        foreach (var (rz, rh, rphase, rhex) in ranges)
        {
            float dist = -rz;
            var rMesh = assets.CreateHeightField(-dist * 1.12f, dist * 1.12f, rz - 1900.0f, rz + 1400.0f, 160, 14, (x, z) =>
            {
                float bearing = x / dist;
                float shoulder = 0.55f + 0.25f * MathF.Sin(bearing * 3.1f + rphase) + 0.14f * MathF.Cos(bearing * 7.2f - rphase);
                float detail = 0.025f * MathF.Sin(bearing * 67.0f + rphase) + 0.014f * MathF.Sin(bearing * 137.0f + rphase * 2.0f);
                float cross = MathF.Max(0.0f, 1.0f - MathF.Abs(z - rz) / (z < rz ? 1900.0f : 1400.0f));
                return -18.0f + rh * (shoulder + detail) * MathF.Pow(cross, 0.62f);
            });
            scene.CustomMeshes.Add(rMesh);
            Add(scene, rMesh, Matrix4x4.Identity, SkyGrade.HexToLinear(rhex), 0.98f, 0.0f, 0.0f, false, false);
        }

        // Enoshima Island & Sea Candle lighthouse
        var enoshima = assets.CreateHeightField(850f, 1760f, -4370f, -3500f, 56, 36, (x, z) =>
        {
            float rx = (x - 1300.0f) / 470.0f;
            float rz = (z + 3930.0f) / 420.0f;
            float r = MathF.Sqrt(rx * rx + rz * rz);
            return -12.0f + MathF.Pow(MathF.Max(0.0f, 1.0f - r * r), 0.55f) * 94.0f +
                   MathF.Sin(x * 0.07f) * MathF.Sin(z * 0.055f) * MathF.Max(0.0f, 1.0f - r) * 4.0f;
        });
        scene.CustomMeshes.Add(enoshima);
        Add(scene, enoshima, Matrix4x4.Identity, SkyGrade.HexToLinear("#1d302f"), 0.96f, 0.0f, 0.0f, false, false);
        Add(scene, assets.CylinderMesh, ScaleTrans(3.2f, 50.0f, 3.2f, 1220.0f, 99.0f, -3880.0f), SkyGrade.HexToLinear("#4a5048"), 0.7f, 0.1f, 0.0f, false, false);

        // Foreground concrete breakwater & boulders
        Add(scene, assets.BoxMesh,
            Matrix4x4.CreateScale(19.0f, 3.8f, 8.0f) * Matrix4x4.CreateRotationY(-0.17f) * Matrix4x4.CreateTranslation(41.0f, 0.95f, -57.0f),
            SkyGrade.HexToLinear("#3c413a"), 0.85f, 0.0f, 0.0f, true, true);

        scene.CastShadows = false;
        camera.ConfigureOrbit(new Vector3(0.0f, 8.0f, 75.0f), new Vector3(0.0f, 95.0f, -2500.0f), 42.0f, 1.0f, 120_000.0f);
    }

    // -------------------------------------------------------------------------
    // 10..13: LUT Visualizers
    // -------------------------------------------------------------------------
    private static void BuildLutViewer(DemoSceneData scene, SkySystem sky, OrbitFlyCamera camera, LutViewKind kind)
    {
        sky.Config.TimeOfDay = 16.5f;
        scene.LutViewer = kind;
        scene.LutSliceIndex = 10;
        scene.LutGain = kind == LutViewKind.AerialPerspectiveRgb ? 2.5f : 1.0f;
        scene.CastShadows = false;
        camera.ConfigureOrbit(new Vector3(0.0f, 6.0f, 10.0f), new Vector3(0.0f, 3.0f, -50.0f), 60.0f, 0.5f, 100_000.0f);
    }

    // -------------------------------------------------------------------------
    // 17: HTML Water Effect (FFT Ocean + Clipmap Foam + CDLOD + 2-Layer Clouds)
    // -------------------------------------------------------------------------
    private static void BuildHtmlWaterEffect(DemoSceneData scene, OrbitFlyCamera camera)
    {
        scene.RenderSkyDome = false;
        scene.CastShadows = false;
        float pitchRad = 5.5f * (MathF.PI / 180.0f);
        camera.ConfigureFreeFly(
            new Vector3(0.0f, 2.4f, 0.0f),
            new Vector3(0.0f, 2.4f - 100.0f * MathF.Sin(pitchRad), -100.0f * MathF.Cos(pitchRad)),
            fovDeg: 58.0f,
            nearPlane: 0.05f,
            farPlane: 200_000.0f,
            speed: 12.0f,
            minFloorY: -25.0f);
    }

    // -------------------------------------------------------------------------
    // 18: WebGPU Atmosphere (JolifantoBambla dual-sun Hillaire model + PBR reference spheres)
    // -------------------------------------------------------------------------
    private static void BuildWebGpuAtmosphere(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        scene.WebGpuConfig = new WebGpuAtmosphereConfig();

        var cfg = sky.Config;
        cfg.ManualSun = true;
        cfg.ManualElevationDeg = 12.0f;
        cfg.ManualAzimuthDeg = 135.0f;
        cfg.Exposure = 40.0f;
        cfg.Turbidity = 1.4f;
        sky.ApplyTurbidity();
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.HazeStrength = 1.0f;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 220.0f;
        cfg.ToneMapper = ToneMapperMode.AgX;
        cfg.ToneMapExposure = 0.5f;

        Add(scene, assets.PlaneMesh, ScaleTrans(400.0f, 1.0f, 400.0f, 0.0f, 0.0f, 0.0f),
            new(0.22f, 0.24f, 0.26f), 0.94f, 0.0f, 0.25f, false, true);

        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, -3.5f, 1.6f, 0.0f),
            new(0.96f, 0.96f, 0.96f), 0.02f, 1.0f, 0.0f, true, true);

        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, 0.0f, 1.6f, 0.0f),
            new(0.88f, 0.65f, 0.35f), 0.30f, 1.0f, 0.0f, true, true);

        Add(scene, assets.SphereMesh, ScaleTrans(1.6f, 1.6f, 1.6f, 3.5f, 1.6f, 0.0f),
            new(0.70f, 0.72f, 0.75f), 0.88f, 0.0f, 0.0f, true, true);

        scene.ShadowVolumeHalfExtent = 50.0f;
        scene.ShadowVolumeFar = 250.0f;
        camera.ConfigureOrbit(new Vector3(0.0f, 3.5f, 13.0f), new Vector3(0.0f, 1.6f, 0.0f), 58.0f, 0.2f, 200_000.0f);
    }

    // -------------------------------------------------------------------------
    // 19: Yisky Hillaire Sky & Clouds (yisky/hillaire-sky-webgpu + ground terrain & forest)
    // -------------------------------------------------------------------------
    private static void BuildYiskyHillaireSky(DemoSceneData scene, SceneAssets assets, SkySystem sky, OrbitFlyCamera camera)
    {
        scene.YiskyConfig = new YiskySkyConfig();

        var cfg = sky.Config;
        cfg.TimeOfDay = 13.5f;
        cfg.Exposure = 40.0f;
        cfg.Turbidity = 1.2f;
        sky.ApplyTurbidity();
        cfg.PostMode = PostProcessMode.AerialPerspectiveHaze;
        cfg.HazeStrength = 1.0f;
        cfg.ShadowedHazeShafts = true;
        cfg.ShadowMarchMaxDistM = 250.0f;
        cfg.ToneMapper = ToneMapperMode.AgX;
        cfg.ToneMapExposure = 0.5f;

        // Ground landscape plane
        Add(scene, assets.PlaneMesh, ScaleTrans(600.0f, 1.0f, 600.0f, 0.0f, 0.0f, 0.0f),
            new(0.20f, 0.25f, 0.18f), 0.95f, 0.0f, 0.3f, false, true);

        // Scattered instanced trees / pillars representing yisky forest
        for (int i = 0; i < 12; i++)
        {
            float angle = (i / 12.0f) * MathF.PI * 2.0f;
            float r = 12.0f + (i * 7) % 25;
            float px = MathF.Cos(angle) * r;
            float pz = MathF.Sin(angle) * r;
            Add(scene, assets.CylinderMesh, ScaleTrans(0.6f, 5.0f, 0.6f, px, 2.5f, pz),
                new(0.35f, 0.25f, 0.18f), 0.95f, 0.0f, 0.0f, true, true);
            Add(scene, assets.ConeMesh, ScaleTrans(2.2f, 6.0f, 2.2f, px, 6.5f, pz),
                new(0.22f, 0.38f, 0.20f), 0.90f, 0.0f, 0.0f, true, true);
        }

        scene.ShadowVolumeHalfExtent = 60.0f;
        scene.ShadowVolumeFar = 300.0f;
        camera.ConfigureOrbit(new Vector3(0.0f, 4.0f, 15.0f), new Vector3(0.0f, 2.0f, 0.0f), 60.0f, 0.2f, 200_000.0f);
    }

    private static Matrix4x4 ScaleTrans(float sx, float sy, float sz, float tx, float ty, float tz)
        => Matrix4x4.CreateScale(sx, sy, sz) * Matrix4x4.CreateTranslation(tx, ty, tz);

    private static void Add(
        DemoSceneData scene,
        SceneMesh mesh,
        in Matrix4x4 model,
        Vector3 color,
        float roughness,
        float metallic,
        float checkerScale,
        bool castShadow,
        bool receiveShadow)
    {
        scene.Objects.Add(new SceneObjectInstance(mesh, model, color, roughness, metallic, checkerScale, castShadow, receiveShadow));
    }
}
