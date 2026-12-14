namespace PmndrsSky.Demos;

public enum DemoId
{
    BakedSpheres = 0,          // 01/02/C1/React: Mirror & PBR spheres on matte ground
    AerialPerspectiveTerrain,  // 03/C2: Terrain ridge cones (1.5km..50km) with 3D AP haze
    LiveSky,                   // 04: Continuous real-time sun cycle & per-frame LUT rebake
    PlanetScale,               // 05/C3: Curved Earth sphere + surface patch + PlanetFlightControls
    SpaceToGround,             // 07: Cinematic 500km -> 50m orbital descent with altitude exposure
    NightSky,                  // 14: Midnight + Moon phases + 40 ridges + foreground trees/rocks + Stars & Milky Way
    GroundedSkybox,            // 15: GroundedSkybox virtual projection sphere + 3 reference spheres
    ShadowedHaze,              // 22: 1km monolith sphere + towers + low 15.5 deg sun volumetric light shafts
    SkyHeightFog,              // 24: Analytic exponential height fog vs aerial perspective haze
    GhibliGrade,               // 25/C6: Stylized Storybook / BlueNight grade + cottage + hero camphor tree + hills
    CityParis,                 // C4: ~2km Paris grid of city blocks + Eiffel lattice spire + shadows
    FujiSagamiBay,             // Fuji: Sagami Bay water surface + Mt. Fuji cone + print framing guide
    LutTransmittance,          // 10: Transmittance LUT fullscreen visualizer
    LutMultiScatter,           // 11: Multi-Scatter LUT fullscreen visualizer
    LutSkyView,                // 12: Sky-View LUT fullscreen visualizer
    LutAerialPerspective,      // 13: 3D Aerial Perspective Froxel LUT slice visualizer
    HtmlWaterEffect,           // 17: nathan-hekman/html-water-effect FFT ocean + clouds + AgX bloom
    WebGpuAtmosphere,          // 18: JolifantoBambla/webgpu-sky-atmosphere dual-sun Hillaire atmosphere
    YiskyHillaireSky           // 19: yisky/hillaire-sky-webgpu volumetric clouds, auto-exposure, bloom, glare, grade
}

public sealed record DemoDescriptor(DemoId Id, string Label, string Description);

public static class DemoCatalog
{
    public static readonly DemoDescriptor[] All =
    [
        new(DemoId.BakedSpheres,             "01/02  Baked Sky & PBR Spheres",       "Mirror + rough metal PBR spheres validating SkyCube & PMREM IBL"),
        new(DemoId.AerialPerspectiveTerrain, "03/C2  Aerial-Perspective Terrain",    "Cones stepping 1.5km..50km into horizon through 3D AP froxel haze"),
        new(DemoId.LiveSky,                  "04     Live Sky (Continuous Cycle)",   "Dynamic time-of-day with real-time per-frame SkyView + PMREM rebakes"),
        new(DemoId.PlanetScale,              "05/C3  Planet-Scale & Flight",         "Curved 6360km planet shell, surface objects, radial flight (25m..500km)"),
        new(DemoId.SpaceToGround,            "07     Space-to-Ground Descent",       "Cinematic exponential orbit descent 500km -> 50m + log-lerp exposure"),
        new(DemoId.NightSky,                 "14     Moonlit Night & Milky Way",     "40 mountain ridges, trees/rocks casting moonlight shadows, 9034 stars"),
        new(DemoId.GroundedSkybox,           "15     Grounded Skybox",               "Virtual ground-projected skybox dome + mirror/matte/metal spheres"),
        new(DemoId.ShadowedHaze,             "22     Shadowed Haze (Light Shafts)",  "1km sphere + tower row casting volumetric shadow-map shafts"),
        new(DemoId.SkyHeightFog,             "24     Sky-Coloured Height Fog",       "Analytic exponential height fog tier vs 3D aerial-perspective haze"),
        new(DemoId.GhibliGrade,              "25/C6  Ghibli Countryside & Grade",    "Stylized Storybook keyframe grade, hills, cottage, hero camphor tree"),
        new(DemoId.CityParis,                "C4     Paris City Scale (2km Grid)",   "Dense urban blocks + central lattice tower + directional shadows"),
        new(DemoId.FujiSagamiBay,            "Fuji   Sagami Bay & Mt. Fuji",         "Coastal water bay, volcanic cone silhouette & print framing"),
        new(DemoId.LutTransmittance,         "10     LUT: Transmittance",            "Precomputed optical transmittance LUT (viewZenith x altitude)"),
        new(DemoId.LutMultiScatter,          "11     LUT: Multi-Scatter",            "Isotropic multiple-scattering LUT (cosSunZenith x altitude)"),
        new(DemoId.LutSkyView,               "12     LUT: Sky-View",                 "Non-linear horizon-focused 360 sky radiance LUT"),
        new(DemoId.LutAerialPerspective,     "13     LUT: Aerial Perspective (3D)",  "32-slice camera frustum froxel LUT (RGB inscatter & Alpha transmittance)"),
        new(DemoId.HtmlWaterEffect,          "17     HTML Water Effect (FFT Ocean)", "6-cascade 256x256 Tessendorf IFFT ocean, LEAN glitter, clipmap foam, CDLOD 160km mesh, 2-layer AA clouds & AgX bloom"),
        new(DemoId.WebGpuAtmosphere,         "18     WebGPU Atmosphere (Dual Sun)",  "JolifantoBambla webgpu-sky-atmosphere Hillaire model with dual suns & advanced Mie phase"),
        new(DemoId.YiskyHillaireSky,         "19     Yisky Hillaire Sky & Clouds",   "yisky hillaire-sky-webgpu with volumetric clouds, auto-exposure, bloom, glare & grading"),
    ];
}
