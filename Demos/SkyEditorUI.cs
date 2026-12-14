using System.Numerics;
using ImGuiNET;
using PmndrsSky.Core;
using PmndrsSky.Sky;
using PmndrsSky.Water;

namespace PmndrsSky.Demos;

public sealed class SkyEditorUI
{
    public bool ShowInspector { get; set; } = true;
    private int _selectedGradeKeyIdx;

    public void Draw(
        DemoSceneData scene,
        SkySystem sky,
        OrbitFlyCamera camera,
        double fps,
        Action<DemoId> onSelectDemo,
        Action onCopyJsonHint,
        WaterOceanDemo? waterDemo = null)
    {
        DrawTopHud(scene, sky, camera, fps, onSelectDemo, waterDemo);
        if (!ShowInspector) return;

        ImGui.SetNextWindowPos(new Vector2(12, 92), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(360, 740), ImGuiCond.FirstUseEver);

        if (ImGui.Begin("PmndrsSky — Vulkan Studio & Demo Suite", ImGuiWindowFlags.NoCollapse))
        {
            DrawDemoSelector(scene, onSelectDemo);

            if (scene.Id == DemoId.HtmlWaterEffect && waterDemo != null)
            {
                DrawWaterOceanSection(waterDemo, camera);
                DrawCameraSection(camera);
            }
            else if (scene.Id == DemoId.WebGpuAtmosphere && scene.WebGpuConfig != null)
            {
                DrawWebGpuAtmosphereSection(scene.WebGpuConfig, sky);
                DrawCameraSection(camera);
            }
            else if (scene.Id == DemoId.YiskyHillaireSky && scene.YiskyConfig != null)
            {
                DrawYiskySkySection(scene.YiskyConfig, sky);
                DrawCameraSection(camera);
            }
            else
            {
                DrawDemoSpecificSection(scene, sky, camera);
                DrawCameraSection(camera);
                DrawAtmosphereSection(sky);
                DrawEphemerisSection(scene, sky);
                DrawMoonAndStarsSection(sky);
                DrawGradeEditorSection(sky);
                DrawPostAndTonemapSection(sky, onCopyJsonHint);
            }
        }
        ImGui.End();
    }

    private void DrawTopHud(
        DemoSceneData scene,
        SkySystem sky,
        OrbitFlyCamera camera,
        double fps,
        Action<DemoId> onSelectDemo,
        WaterOceanDemo? waterDemo)
    {
        ImGui.SetNextWindowPos(new Vector2(12, 12), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(680, 0), ImGuiCond.Always);
        ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar |
                                 ImGuiWindowFlags.AlwaysAutoResize |
                                 ImGuiWindowFlags.NoSavedSettings |
                                 ImGuiWindowFlags.NoNav;

        if (ImGui.Begin("##TopHud", flags))
        {
            var desc = DemoCatalog.All[(int)scene.Id];
            ImGui.Text($"{desc.Label}   |   {fps:F0} FPS");
            ImGui.SameLine();
            if (ImGui.SmallButton("< Prev"))
            {
                int prev = ((int)scene.Id - 1 + DemoCatalog.All.Length) % DemoCatalog.All.Length;
                onSelectDemo((DemoId)prev);
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Next >"))
            {
                int next = ((int)scene.Id + 1) % DemoCatalog.All.Length;
                onSelectDemo((DemoId)next);
            }
            ImGui.SameLine();
            if (ImGui.SmallButton(ShowInspector ? "Hide [H]" : "Show [H]"))
            {
                ShowInspector = !ShowInspector;
            }

            if (scene.Id == DemoId.HtmlWaterEffect && waterDemo != null)
            {
                var wc = waterDemo.Config;
                ImGui.TextDisabled(
                    $"Sun {wc.SunElevDeg:F1} deg, Az {wc.SunAzimDeg:F0} deg  |  " +
                    $"Wind {wc.WindSpeed:F1} m/s  |  CDLOD {wc.ActiveNodes} nodes  |  " +
                    "Drag: Look · WASD/QE: Fly · Shift: Boost");
            }
            else
            {
                ImGui.TextDisabled(
                    $"Sun Elev {sky.EvaluatedSunElevationDeg:F1} deg, Az {sky.EvaluatedSunAzimuthDeg:F1} deg  |  " +
                    $"Alt {camera.PlanetAltitudeM:F0} m  |  " +
                    "Drag: Look/Orbit · Wheel: Zoom/Alt · WASD: Move · [Space]: Play");
            }
        }
        ImGui.End();
    }

    private static void DrawDemoSelector(DemoSceneData scene, Action<DemoId> onSelectDemo)
    {
        var current = DemoCatalog.All[(int)scene.Id];
        if (ImGui.CollapsingHeader("1. Translated Demos (All 17 Scenes)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginCombo("Active Demo", current.Label))
            {
                for (int i = 0; i < DemoCatalog.All.Length; i++)
                {
                    var d = DemoCatalog.All[i];
                    bool selected = d.Id == scene.Id;
                    if (ImGui.Selectable(d.Label, selected))
                    {
                        onSelectDemo(d.Id);
                    }
                    if (selected) ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            ImGui.TextWrapped(current.Description);
        }
    }

    private static void DrawDemoSpecificSection(DemoSceneData scene, SkySystem sky, OrbitFlyCamera camera)
    {
        bool hasSpecific = scene.Id is DemoId.SpaceToGround or DemoId.PlanetScale or DemoId.GroundedSkybox or DemoId.FujiSagamiBay ||
                           scene.LutViewer != LutViewKind.None;
        if (!hasSpecific) return;

        if (!ImGui.CollapsingHeader("2. Scene-Specific Controls", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        if (scene.Id is DemoId.SpaceToGround)
        {
            if (ImGui.Button("Replay Orbital Descent (400 km -> 300 m)"))
            {
                camera.ReplayDescent();
            }
            ImGui.ProgressBar(camera.DescentProgress, new Vector2(-1, 0),
                camera.DescentActive ? $"Descending ({camera.PlanetAltitudeM:F0} m)" : "Free Flight Ready");
            bool autoExp = scene.DriveDescentExposure;
            if (ImGui.Checkbox("Altitude-Keyed Auto Exposure", ref autoExp))
                scene.DriveDescentExposure = autoExp;
        }

        if (scene.Id is DemoId.PlanetScale or DemoId.SpaceToGround)
        {
            ImGui.Text("Quick Altitude Jumps:");
            if (ImGui.SmallButton("50 m")) { camera.SetMode(CameraControlMode.PlanetFlight); camera.PlanetFlight.SetAltitudeM(50f); }
            ImGui.SameLine();
            if (ImGui.SmallButton("2 km")) { camera.SetMode(CameraControlMode.PlanetFlight); camera.PlanetFlight.SetAltitudeM(2_000f); }
            ImGui.SameLine();
            if (ImGui.SmallButton("40 km")) { camera.SetMode(CameraControlMode.PlanetFlight); camera.PlanetFlight.SetAltitudeM(40_000f); }
            ImGui.SameLine();
            if (ImGui.SmallButton("400 km")) { camera.SetMode(CameraControlMode.PlanetFlight); camera.PlanetFlight.SetAltitudeM(400_000f); }
        }

        if (scene.Id == DemoId.GroundedSkybox)
        {
            float h = scene.GroundedHeight;
            if (ImGui.SliderFloat("Projection Height (m)", ref h, 0.5f, 30.0f))
                scene.GroundedHeight = h;

            float r = scene.GroundedRadius;
            if (ImGui.SliderFloat("Dome Radius (m)", ref r, 40.0f, 1000.0f))
                scene.GroundedRadius = r;

            bool refl = scene.GroundedReflective;
            if (ImGui.Checkbox("Mirror Floor (Reflective)", ref refl))
            {
                scene.GroundedReflective = refl;
                sky.Config.MirrorBelowHorizon = refl;
                sky.MarkCubeDirty();
            }
        }

        if (scene.Id == DemoId.FujiSagamiBay)
        {
            ImGui.Text("Fuji Print Moods:");
            if (ImGui.SmallButton("Dusk"))
            {
                sky.Config.ManualElevationDeg = -1.5f;
                sky.Config.Exposure = 24.0f;
                sky.Config.Turbidity = 2.2f;
                sky.Config.ToneMapExposure = 1.0f;
                sky.ApplyTurbidity();
                sky.MarkSunDirty();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Haze"))
            {
                sky.Config.ManualElevationDeg = 4.0f;
                sky.Config.Exposure = 22.0f;
                sky.Config.Turbidity = 2.8f;
                sky.Config.ToneMapExposure = 0.25f;
                sky.ApplyTurbidity();
                sky.MarkSunDirty();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("Night"))
            {
                sky.Config.ManualElevationDeg = -7.0f;
                sky.Config.Exposure = 32.0f;
                sky.Config.Turbidity = 2.0f;
                sky.Config.ToneMapExposure = 1.0f;
                sky.ApplyTurbidity();
                sky.MarkSunDirty();
            }
        }

        if (scene.LutViewer != LutViewKind.None)
        {
            float gain = scene.LutGain;
            if (ImGui.SliderFloat("LUT Gain", ref gain, 0.1f, 20.0f))
                scene.LutGain = gain;

            if (scene.LutViewer is LutViewKind.AerialPerspectiveRgb or LutViewKind.AerialPerspectiveAlpha)
            {
                int slice = scene.LutSliceIndex;
                int maxSlice = Math.Max(0, sky.AerialPerspectiveDepthSlices - 1);
                if (ImGui.SliderInt("3D Froxel Slice", ref slice, 0, maxSlice))
                    scene.LutSliceIndex = slice;

                bool alphaOnly = scene.LutViewer == LutViewKind.AerialPerspectiveAlpha;
                if (ImGui.Checkbox("Show Transmittance (Alpha)", ref alphaOnly))
                    scene.LutViewer = alphaOnly ? LutViewKind.AerialPerspectiveAlpha : LutViewKind.AerialPerspectiveRgb;
            }
        }
    }

    private static void DrawWaterOceanSection(WaterOceanDemo waterDemo, OrbitFlyCamera camera)
    {
        var cfg = waterDemo.Config;

        if (ImGui.CollapsingHeader("2. Ocean Presets & Telemetry", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.SmallButton("Golden Sunset")) cfg.ApplyPreset(WaterOceanPreset.GoldenSunset);
            ImGui.SameLine();
            if (ImGui.SmallButton("Glassy Swell")) cfg.ApplyPreset(WaterOceanPreset.CalmGlassySwell);

            if (ImGui.SmallButton("North Atlantic")) cfg.ApplyPreset(WaterOceanPreset.StormyNorthAtlantic);
            ImGui.SameLine();
            if (ImGui.SmallButton("Deep Offshore")) cfg.ApplyPreset(WaterOceanPreset.DeepBlueOffshore);

            ImGui.TextDisabled($"Surface Probe: {cfg.WaterHeightUnderCamera:+0.00;-0.00;0.00} m  |  Cam Y: {camera.Position.Y:F2} m");
            ImGui.TextDisabled($"CDLOD Nodes Drawn: {cfg.ActiveNodes}");
        }

        if (ImGui.CollapsingHeader("3. Wind Spectrum & Swell (6-Cascade IFFT)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float wind = cfg.WindSpeed;
            if (ImGui.SliderFloat("Wind Speed (m/s)", ref wind, 0.5f, 30.0f))
            {
                cfg.WindSpeed = wind;
                cfg.MarkSpectrumDirty();
            }

            float windDir = cfg.WindDirDeg;
            if (ImGui.SliderFloat("Wind Dir (deg)", ref windDir, 0.0f, 360.0f))
            {
                cfg.WindDirDeg = windDir;
                cfg.MarkSpectrumDirty();
            }

            float fetch = cfg.FetchKm;
            if (ImGui.SliderFloat("Fetch (km)", ref fetch, 2.0f, 500.0f))
            {
                cfg.FetchKm = fetch;
                cfg.MarkSpectrumDirty();
            }

            float chop = cfg.Choppiness;
            if (ImGui.SliderFloat("Choppiness", ref chop, 0.0f, 2.0f))
                cfg.Choppiness = chop;

            ImGui.Separator();
            float swellHs = cfg.SwellHs;
            if (ImGui.SliderFloat("Swell Hs (m)", ref swellHs, 0.0f, 6.0f))
            {
                cfg.SwellHs = swellHs;
                cfg.MarkSpectrumDirty();
            }

            float swellLen = cfg.SwellLength;
            if (ImGui.SliderFloat("Swell Wavelength (m)", ref swellLen, 40.0f, 450.0f))
            {
                cfg.SwellLength = swellLen;
                cfg.MarkSpectrumDirty();
            }

            float swellDir = cfg.SwellDirDeg;
            if (ImGui.SliderFloat("Swell Dir (deg)", ref swellDir, 0.0f, 360.0f))
            {
                cfg.SwellDirDeg = swellDir;
                cfg.MarkSpectrumDirty();
            }

            float swellSpread = cfg.SwellSpread;
            if (ImGui.SliderFloat("Swell Spread (cos^2s)", ref swellSpread, 4.0f, 96.0f))
            {
                cfg.SwellSpread = swellSpread;
                cfg.MarkSpectrumDirty();
            }
        }

        if (ImGui.CollapsingHeader("4. Optics, Foam & Atmosphere", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float turb = cfg.Turbidity;
            if (ImGui.SliderFloat("Water Turbidity", ref turb, 0.0f, 3.0f))
                cfg.Turbidity = turb;

            float foam = cfg.Foam;
            if (ImGui.SliderFloat("Foam Gain", ref foam, 0.0f, 3.0f))
                cfg.Foam = foam;

            float sunElev = cfg.SunElevDeg;
            if (ImGui.SliderFloat("Sun Elevation (deg)", ref sunElev, -3.0f, 80.0f))
            {
                cfg.SunElevDeg = sunElev;
                cfg.MarkEnvDirty();
            }

            float sunAzim = cfg.SunAzimDeg;
            if (ImGui.SliderFloat("Sun Azimuth (deg)", ref sunAzim, -180.0f, 180.0f))
            {
                cfg.SunAzimDeg = sunAzim;
                cfg.MarkEnvDirty();
            }

            float haze = cfg.Haze;
            if (ImGui.SliderFloat("Hillaire Haze", ref haze, 0.0f, 8.0f))
            {
                cfg.Haze = haze;
                cfg.MarkLutDirty();
            }

            float clouds = cfg.Clouds;
            if (ImGui.SliderFloat("Cumulus Cover", ref clouds, 0.0f, 1.0f))
            {
                cfg.Clouds = clouds;
                cfg.MarkEnvDirty();
            }

            float veil = cfg.Veil;
            if (ImGui.SliderFloat("High Cirrus Veil", ref veil, 0.0f, 1.0f))
            {
                cfg.Veil = veil;
                cfg.MarkEnvDirty();
            }
        }

        if (ImGui.CollapsingHeader("5. AgX Post, Bloom & Diagnostics"))
        {
            float exp = cfg.Exposure;
            if (ImGui.SliderFloat("Exposure", ref exp, 0.2f, 4.0f))
                cfg.Exposure = exp;

            float bloom = cfg.Bloom;
            if (ImGui.SliderFloat("Bloom Strength", ref bloom, 0.0f, 0.35f))
                cfg.Bloom = bloom;

            string[] debugModes =
            [
                "0: Final AgX Ocean",
                "1: Foam & Jacobian",
                "2: Sky Reflection",
                "3: Schlick Fresnel",
                "4: Body & SSS",
                "5: Lit Foam Only",
                "6: Zenith Sky Radiance",
                "7: Raw Foam Clipmap",
                "8: Wireframe / Grid Debug"
            ];
            int dbg = cfg.DebugMode;
            if (ImGui.Combo("Debug View", ref dbg, debugModes, debugModes.Length))
                cfg.DebugMode = dbg;

            bool keepAbove = cfg.KeepAboveWaves;
            if (ImGui.Checkbox("Keep Camera Above Waves", ref keepAbove))
                cfg.KeepAboveWaves = keepAbove;
        }
    }

    private static void DrawCameraSection(OrbitFlyCamera camera)
    {
        if (!ImGui.CollapsingHeader("Camera")) return;

        int mode = (int)camera.Mode;
        if (camera.Mode is not CameraControlMode.SpaceToGroundDescent)
        {
            if (ImGui.RadioButton("Orbit", ref mode, (int)CameraControlMode.Orbit)) camera.SetMode(CameraControlMode.Orbit);
            ImGui.SameLine();
            if (ImGui.RadioButton("Free-Fly", ref mode, (int)CameraControlMode.FreeFly)) camera.SetMode(CameraControlMode.FreeFly);
            if (camera.Mode == CameraControlMode.PlanetFlight)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("[PlanetFlight]");
            }
        }

        float fov = camera.FovDeg;
        if (ImGui.SliderFloat("Field of View", ref fov, 20.0f, 100.0f))
            camera.FovDeg = fov;

        if (camera.Mode == CameraControlMode.Orbit)
        {
            bool autoRot = camera.AutoRotate;
            if (ImGui.Checkbox("Auto Rotate", ref autoRot))
                camera.AutoRotate = autoRot;
        }
        else if (camera.Mode == CameraControlMode.FreeFly)
        {
            float spd = camera.FlySpeed;
            if (ImGui.SliderFloat("Fly Speed (m/s)", ref spd, 2.0f, 2000.0f))
                camera.FlySpeed = spd;
        }
    }

    private static void DrawAtmosphereSection(SkySystem sky)
    {
        if (!ImGui.CollapsingHeader("Atmosphere & Scattering")) return;

        var cfg = sky.Config;
        string[] presetNames = ["Earth", "Mars", "Titan"];
        int presetIdx = (int)cfg.Preset;
        if (ImGui.Combo("Planet Preset", ref presetIdx, presetNames, presetNames.Length))
            sky.SetPreset((SkyPresetKind)presetIdx);

        string[] qualNames = ["Low", "Medium", "High"];
        int qualIdx = (int)cfg.Quality;
        if (ImGui.Combo("LUT Quality", ref qualIdx, qualNames, qualNames.Length))
            sky.SetQuality((SkyQuality)qualIdx);

        float exp = cfg.Exposure;
        if (ImGui.SliderFloat("Sky Luminance Scale", ref exp, 1.0f, 100.0f))
        {
            cfg.Exposure = exp;
            sky.MarkCubeDirty();
        }

        float turb = cfg.Turbidity;
        if (ImGui.SliderFloat("Turbidity (Mie)", ref turb, 0.0f, 6.0f))
        {
            cfg.Turbidity = turb;
            sky.ApplyTurbidity();
        }

        float mieG = sky.Atmosphere.MiePhaseG;
        if (ImGui.SliderFloat("Mie Anisotropy (g)", ref mieG, 0.0f, 0.96f))
        {
            sky.Atmosphere.MiePhaseG = mieG;
            sky.MarkAtmosDirty();
        }

        Vector3 albedo = sky.Atmosphere.GroundAlbedo;
        if (ImGui.ColorEdit3("Ground Albedo", ref albedo))
        {
            sky.Atmosphere.GroundAlbedo = albedo;
            sky.MarkAtmosDirty();
        }

        float ms = sky.Atmosphere.MultiScatteringFactor;
        if (ImGui.SliderFloat("Multi-Scatter Factor", ref ms, 0.0f, 2.5f))
        {
            sky.Atmosphere.MultiScatteringFactor = ms;
            sky.MarkAtmosDirty();
        }

        bool mirror = cfg.MirrorBelowHorizon;
        if (ImGui.Checkbox("Mirror Below Horizon", ref mirror))
        {
            cfg.MirrorBelowHorizon = mirror;
            sky.MarkCubeDirty();
        }
    }

    private static void DrawEphemerisSection(DemoSceneData scene, SkySystem sky)
    {
        if (!ImGui.CollapsingHeader("Solar Ephemeris & Sun")) return;

        var cfg = sky.Config;
        bool play = scene.AutoPlayTime;
        if (ImGui.Checkbox("Animate TimeOfDay [Space]", ref play))
            scene.AutoPlayTime = play;

        if (scene.AutoPlayTime)
        {
            float spd = scene.TimeSpeedHoursPerSec;
            if (ImGui.SliderFloat("Cycle Speed (hr/s)", ref spd, 0.05f, 6.0f))
                scene.TimeSpeedHoursPerSec = spd;
        }

        bool manual = cfg.ManualSun;
        if (ImGui.Checkbox("Manual Sun Angles", ref manual))
        {
            cfg.ManualSun = manual;
            sky.MarkSunDirty();
        }

        if (cfg.ManualSun)
        {
            float elev = cfg.ManualElevationDeg;
            if (ImGui.SliderFloat("Sun Elevation (deg)", ref elev, -25.0f, 90.0f))
            {
                cfg.ManualElevationDeg = elev;
                sky.MarkSunDirty();
            }
            float az = cfg.ManualAzimuthDeg;
            if (ImGui.SliderFloat("Sun Azimuth (deg)", ref az, 0.0f, 360.0f))
            {
                cfg.ManualAzimuthDeg = az;
                sky.MarkSunDirty();
            }
        }
        else
        {
            float tod = cfg.TimeOfDay;
            if (ImGui.SliderFloat("Time of Day (hr)", ref tod, 0.0f, 24.0f))
            {
                cfg.TimeOfDay = tod;
                sky.MarkSunDirty();
            }
            float doy = cfg.DayOfYear;
            if (ImGui.SliderFloat("Day of Year", ref doy, 1.0f, 365.0f))
            {
                cfg.DayOfYear = doy;
                sky.MarkSunDirty();
            }
            float lat = cfg.Latitude;
            if (ImGui.SliderFloat("Latitude (deg)", ref lat, -89.0f, 89.0f))
            {
                cfg.Latitude = lat;
                sky.MarkSunDirty();
            }
        }

        float sunInt = cfg.SunDiscIntensity;
        if (ImGui.SliderFloat("Sun Disc Intensity", ref sunInt, 0.0f, 40.0f))
            cfg.SunDiscIntensity = sunInt;

        float sunLight = cfg.SunLightIntensity;
        if (ImGui.SliderFloat("Sun Light Gain", ref sunLight, 0.0f, 4.0f))
            cfg.SunLightIntensity = sunLight;
    }

    private static void DrawMoonAndStarsSection(SkySystem sky)
    {
        if (!ImGui.CollapsingHeader("Moon, Stars & Milky Way")) return;

        var cfg = sky.Config;
        bool moon = cfg.MoonEnabled;
        if (ImGui.Checkbox("Enable Moon", ref moon))
        {
            cfg.MoonEnabled = moon;
            sky.MarkCubeDirty();
        }

        if (cfg.MoonEnabled)
        {
            float phase = cfg.MoonPhase;
            if (ImGui.SliderFloat("Moon Phase", ref phase, 0.0f, 1.0f))
            {
                cfg.MoonPhase = phase;
                sky.MarkCubeDirty();
            }
            bool phaseShade = cfg.MoonPhaseShading;
            if (ImGui.Checkbox("Phase Terminator Shading", ref phaseShade))
            {
                cfg.MoonPhaseShading = phaseShade;
                sky.MarkCubeDirty();
            }
            float moonInt = cfg.MoonDiscIntensity;
            if (ImGui.SliderFloat("Moon Disc Brightness", ref moonInt, 0.0f, 8.0f))
            {
                cfg.MoonDiscIntensity = moonInt;
                sky.MarkCubeDirty();
            }
            float moonLight = cfg.MoonLightIntensity;
            if (ImGui.SliderFloat("Moonlight Intensity", ref moonLight, 0.0f, 4.0f))
                cfg.MoonLightIntensity = moonLight;
        }

        ImGui.Separator();
        bool stars = cfg.StarsEnabled;
        if (ImGui.Checkbox("Enable Starfield (9034 Stars)", ref stars))
        {
            cfg.StarsEnabled = stars;
            sky.MarkCubeDirty();
        }

        if (cfg.StarsEnabled)
        {
            float si = cfg.StarIntensity;
            if (ImGui.SliderFloat("Star Intensity", ref si, 0.0f, 4.0f)) cfg.StarIntensity = si;
            float ss = cfg.StarSize;
            if (ImGui.SliderFloat("Star PSF Size", ref ss, 0.3f, 2.5f)) cfg.StarSize = ss;
            float stw = cfg.StarTwinkle;
            if (ImGui.SliderFloat("Scintillation Twinkle", ref stw, 0.0f, 1.0f)) cfg.StarTwinkle = stw;
            float mw = cfg.MilkyWayIntensity;
            if (ImGui.SliderFloat("Milky Way Glow", ref mw, 0.0f, 2.5f))
            {
                cfg.MilkyWayIntensity = mw;
                sky.MarkCubeDirty();
            }
        }
    }

    private void DrawGradeEditorSection(SkySystem sky)
    {
        if (!ImGui.CollapsingHeader("SkyGrade Keyframe Editor")) return;

        string[] gradeNames = ["None (Physical)", "BlueNight", "Storybook"];
        int gradeIdx = (int)sky.Config.GradePreset;
        if (ImGui.Combo("Grade Preset", ref gradeIdx, gradeNames, gradeNames.Length))
        {
            sky.SetGradePreset((SkyGradePreset)gradeIdx);
            _selectedGradeKeyIdx = 0;
        }

        var grade = sky.ActiveGrade;
        if (grade == null || grade.Keys.Count == 0)
        {
            ImGui.TextDisabled("Select BlueNight or Storybook to edit grading keyframes.");
            return;
        }

        _selectedGradeKeyIdx = Math.Clamp(_selectedGradeKeyIdx, 0, grade.Keys.Count - 1);
        string[] keyLabels = grade.Keys.Select((k, idx) => $"Key {idx}: {k.Elevation:F0} deg").ToArray();
        ImGui.Combo("Keyframe", ref _selectedGradeKeyIdx, keyLabels, keyLabels.Length);

        var key = grade.Keys[_selectedGradeKeyIdx];
        bool changed = false;

        float sat = key.Saturation;
        if (ImGui.SliderFloat("Saturation", ref sat, 0.0f, 2.0f)) { key.Saturation = sat; changed = true; }

        float temp = key.Temperature;
        if (ImGui.SliderFloat("Temperature", ref temp, -1.0f, 1.0f)) { key.Temperature = temp; changed = true; }

        float hue = key.Hue;
        if (ImGui.SliderFloat("Hue Shift (deg)", ref hue, -90.0f, 90.0f)) { key.Hue = hue; changed = true; }

        var zen = key.Zones[GradeZoneName.Zenith];
        Vector3 zenCol = zen.Color;
        if (ImGui.ColorEdit3("Zenith Tint", ref zenCol)) { zen.Color = zenCol; changed = true; }
        float zenAmt = zen.Amount;
        if (ImGui.SliderFloat("Zenith Amount", ref zenAmt, 0.0f, 1.0f)) { zen.Amount = zenAmt; changed = true; }

        var hor = key.Zones[GradeZoneName.Horizon];
        Vector3 horCol = hor.Color;
        if (ImGui.ColorEdit3("Horizon Tint", ref horCol)) { hor.Color = horCol; changed = true; }
        float horAmt = hor.Amount;
        if (ImGui.SliderFloat("Horizon Amount", ref horAmt, 0.0f, 1.0f)) { hor.Amount = horAmt; changed = true; }

        if (changed)
        {
            grade.NotifyChanged();
            sky.MarkGradeDirty();
        }
    }

    private static void DrawPostAndTonemapSection(SkySystem sky, Action onCopyJsonHint)
    {
        if (!ImGui.CollapsingHeader("Post-Process, Fog & Tonemap")) return;

        var cfg = sky.Config;
        string[] postModes = ["None", "Aerial Perspective Haze", "Height Fog"];
        int pm = (int)cfg.PostMode;
        if (ImGui.Combo("Post Mode", ref pm, postModes, postModes.Length))
            cfg.PostMode = (PostProcessMode)pm;

        if (cfg.PostMode == PostProcessMode.AerialPerspectiveHaze)
        {
            float hs = cfg.HazeStrength;
            if (ImGui.SliderFloat("Haze Strength", ref hs, 0.0f, 2.0f)) cfg.HazeStrength = hs;

            string[] policies = ["Auto (AP+Raymarch)", "Aerial Perspective LUT", "Full Raymarch"];
            int pol = (int)cfg.HazePolicy;
            if (ImGui.Combo("Haze Policy", ref pol, policies, policies.Length)) cfg.HazePolicy = (HazePolicy)pol;

            bool shafts = cfg.ShadowedHazeShafts;
            if (ImGui.Checkbox("Volumetric Light Shafts", ref shafts)) cfg.ShadowedHazeShafts = shafts;

            if (cfg.ShadowedHazeShafts)
            {
                float md = cfg.ShadowMarchMaxDistM;
                if (ImGui.SliderFloat("Shaft Distance (m)", ref md, 40.0f, 20000.0f)) cfg.ShadowMarchMaxDistM = md;
                int st = cfg.ShadowMarchSteps;
                if (ImGui.SliderInt("Shaft March Steps", ref st, 8, 48)) cfg.ShadowMarchSteps = st;
            }
        }
        else if (cfg.PostMode == PostProcessMode.HeightFog)
        {
            float fd = cfg.FogDensity;
            if (ImGui.SliderFloat("Fog Density", ref fd, 0.0f, 3.0f)) cfg.FogDensity = fd;
            float fh = cfg.FogHeightFalloffM;
            if (ImGui.SliderFloat("Height Falloff (m)", ref fh, 5.0f, 500.0f)) cfg.FogHeightFalloffM = fh;
            float fb = cfg.FogBaseHeightM;
            if (ImGui.SliderFloat("Base Height (m)", ref fb, -50.0f, 300.0f)) cfg.FogBaseHeightM = fb;
            float fo = cfg.FogMaxOpacity;
            if (ImGui.SliderFloat("Max Opacity", ref fo, 0.0f, 1.0f)) cfg.FogMaxOpacity = fo;
        }

        ImGui.Separator();
        string[] tmNames = ["ACES Filmic", "AgX", "Neutral", "Linear Clamp"];
        int tm = (int)cfg.ToneMapper;
        if (ImGui.Combo("Tone Mapper", ref tm, tmNames, tmNames.Length))
            cfg.ToneMapper = (ToneMapperMode)tm;

        float tmExp = cfg.ToneMapExposure;
        if (ImGui.SliderFloat("Camera Exposure", ref tmExp, 0.05f, 3.0f))
            cfg.ToneMapExposure = tmExp;

        float dither = cfg.DitherStrength;
        if (ImGui.SliderFloat("Jimenez Dither", ref dither, 0.0f, 2.0f))
            cfg.DitherStrength = dither;

        if (ImGui.Button("Log Active Preset Summary"))
        {
            onCopyJsonHint();
        }
    }

    private static void DrawWebGpuAtmosphereSection(WebGpuAtmosphereConfig wc, SkySystem sky)
    {
        if (ImGui.CollapsingHeader("2. Render Settings (webgpu-sky-atmosphere)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool rayMarch = wc.UseRayMarching;
            if (ImGui.Checkbox("Full-Resolution Ray Marching", ref rayMarch))
                wc.UseRayMarching = rayMarch;

            int minSpp = wc.RayMarchMinSpp;
            if (ImGui.SliderInt("RayMarch Min SPP", ref minSpp, 4, 32))
                wc.RayMarchMinSpp = minSpp;

            int maxSpp = wc.RayMarchMaxSpp;
            if (ImGui.SliderInt("RayMarch Max SPP", ref maxSpp, 16, 64))
                wc.RayMarchMaxSpp = maxSpp;

            bool colTrans = wc.ColoredTransmittance;
            if (ImGui.Checkbox("Colored Transmittance", ref colTrans))
                wc.ColoredTransmittance = colTrans;

            bool distSky = wc.RayMarchDistantSky;
            if (ImGui.Checkbox("RayMarch Distant Sky", ref distSky))
                wc.RayMarchDistantSky = distSky;
        }

        if (ImGui.CollapsingHeader("3. Sun Settings", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float elev = wc.SunElevDeg;
            if (ImGui.SliderFloat("Sun Elevation (deg)", ref elev, -10.0f, 90.0f))
            {
                wc.SunElevDeg = elev;
                sky.Config.ManualElevationDeg = elev;
                sky.MarkSunDirty();
            }

            float azim = wc.SunAzimDeg;
            if (ImGui.SliderFloat("Sun Azimuth (deg)", ref azim, -180.0f, 180.0f))
            {
                wc.SunAzimDeg = azim;
                sky.Config.ManualAzimuthDeg = azim;
                sky.MarkSunDirty();
            }

            float disk = wc.SunDiskDiameter;
            if (ImGui.SliderFloat("Sun Disk Diameter", ref disk, 0.5f, 10.0f))
                wc.SunDiskDiameter = disk;

            float ill = wc.SunDiskIlluminance;
            if (ImGui.SliderFloat("Sun Disk Illuminance", ref ill, 5.0f, 200.0f))
                wc.SunDiskIlluminance = ill;

            Vector3 col = wc.SunColor;
            if (ImGui.ColorEdit3("Sun Color", ref col))
                wc.SunColor = col;
        }

        if (ImGui.CollapsingHeader("4. Second Sun / Moon Settings", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool dual = wc.DualSunEnabled;
            if (ImGui.Checkbox("Enable Second Sun", ref dual))
                wc.DualSunEnabled = dual;

            if (wc.DualSunEnabled)
            {
                float elev = wc.MoonElevDeg;
                if (ImGui.SliderFloat("Second Sun Elev (deg)", ref elev, -10.0f, 90.0f))
                    wc.MoonElevDeg = elev;

                float azim = wc.MoonAzimDeg;
                if (ImGui.SliderFloat("Second Sun Azim (deg)", ref azim, -180.0f, 180.0f))
                    wc.MoonAzimDeg = azim;

                float disk = wc.MoonDiskDiameter;
                if (ImGui.SliderFloat("Second Sun Diameter", ref disk, 0.5f, 10.0f))
                    wc.MoonDiskDiameter = disk;

                float ill = wc.MoonDiskIlluminance;
                if (ImGui.SliderFloat("Second Sun Illuminance", ref ill, 2.0f, 100.0f))
                    wc.MoonDiskIlluminance = ill;

                Vector3 col = wc.MoonColor;
                if (ImGui.ColorEdit3("Second Sun Color", ref col))
                    wc.MoonColor = col;
            }
        }

        if (ImGui.CollapsingHeader("5. Atmosphere Helper (Hillaire)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float rBottom = wc.BottomRadiusKm;
            if (ImGui.SliderFloat("Bottom Radius (km)", ref rBottom, 5000.0f, 8000.0f))
                wc.BottomRadiusKm = rBottom;

            float rHeight = wc.AtmosphereHeightKm;
            if (ImGui.SliderFloat("Atmosphere Height (km)", ref rHeight, 40.0f, 200.0f))
                wc.AtmosphereHeightKm = rHeight;

            float rH = wc.RayleighScaleHeightKm;
            if (ImGui.SliderFloat("Rayleigh Scale Height (km)", ref rH, 2.0f, 16.0f))
                wc.RayleighScaleHeightKm = rH;

            Vector3 rScat = wc.RayleighScattering;
            if (ImGui.ColorEdit3("Rayleigh Scattering", ref rScat))
                wc.RayleighScattering = rScat;

            float mH = wc.MieScaleHeightKm;
            if (ImGui.SliderFloat("Mie Scale Height (km)", ref mH, 0.5f, 4.0f))
                wc.MieScaleHeightKm = mH;

            Vector3 mScat = wc.MieScattering;
            if (ImGui.ColorEdit3("Mie Scattering", ref mScat))
                wc.MieScattering = mScat;

            Vector3 oz = wc.OzoneAbsorption;
            if (ImGui.ColorEdit3("Ozone Absorption", ref oz))
                wc.OzoneAbsorption = oz;

            Vector3 alb = wc.GroundAlbedo;
            if (ImGui.ColorEdit3("Ground Albedo", ref alb))
                wc.GroundAlbedo = alb;
        }

        if (ImGui.CollapsingHeader("6. Debug Views & LUT Visualizers"))
        {
            bool showTrans = wc.ShowTransmittanceLut;
            if (ImGui.Checkbox("Show Transmittance LUT", ref showTrans))
                wc.ShowTransmittanceLut = showTrans;

            bool showMs = wc.ShowMultiScatteringLut;
            if (ImGui.Checkbox("Show Multi-Scattering LUT", ref showMs))
                wc.ShowMultiScatteringLut = showMs;

            bool showSv = wc.ShowSkyViewLut;
            if (ImGui.Checkbox("Show Sky-View LUT", ref showSv))
                wc.ShowSkyViewLut = showSv;

            bool showAp = wc.ShowAerialPerspectiveLut;
            if (ImGui.Checkbox("Show Aerial Perspective LUT", ref showAp))
                wc.ShowAerialPerspectiveLut = showAp;

            if (wc.ShowAerialPerspectiveLut)
            {
                int slice = wc.AerialPerspectiveSlice;
                if (ImGui.SliderInt("AP Froxel Slice", ref slice, 0, 31))
                    wc.AerialPerspectiveSlice = slice;
            }
        }
    }

    private static void DrawYiskySkySection(YiskySkyConfig yc, SkySystem sky)
    {
        if (ImGui.CollapsingHeader("2. Sky & Time (yisky)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            float time = yc.TimeOfDay;
            if (ImGui.SliderFloat("Time of Day (hr)", ref time, 0.0f, 24.0f))
            {
                yc.TimeOfDay = time;
                sky.Config.TimeOfDay = time;
                sky.MarkSunDirty();
            }

            float cov = yc.CloudCoverage;
            if (ImGui.SliderFloat("Cloud Coverage", ref cov, 0.0f, 1.0f))
                yc.CloudCoverage = cov;

            float dens = yc.CloudDensity;
            if (ImGui.SliderFloat("Cloud Density", ref dens, 0.2f, 3.0f))
                yc.CloudDensity = dens;

            float alt = yc.CloudAltitudeKm;
            if (ImGui.SliderFloat("Cloud Altitude (km)", ref alt, 1.0f, 10.0f))
                yc.CloudAltitudeKm = alt;
        }

        if (ImGui.CollapsingHeader("3. Camera & Exposure (Auto-Exposure)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool autoExp = yc.AutoExposureEnabled;
            if (ImGui.Checkbox("Auto-Exposure", ref autoExp))
                yc.AutoExposureEnabled = autoExp;

            float exp = yc.Exposure;
            if (ImGui.SliderFloat("Manual Exposure", ref exp, 0.1f, 5.0f))
                yc.Exposure = exp;

            float spd = yc.ExposureSpeed;
            if (ImGui.SliderFloat("Adaptation Speed", ref spd, 0.2f, 8.0f))
                yc.ExposureSpeed = spd;
        }

        if (ImGui.CollapsingHeader("4. Post Effects (Bloom & Glare)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            bool bloom = yc.BloomEnabled;
            if (ImGui.Checkbox("Bloom Enabled", ref bloom))
                yc.BloomEnabled = bloom;

            float bStr = yc.BloomStrength;
            if (ImGui.SliderFloat("Bloom Strength", ref bStr, 0.0f, 0.5f))
                yc.BloomStrength = bStr;

            bool glare = yc.GlareEnabled;
            if (ImGui.Checkbox("Sun Glare Enabled", ref glare))
                yc.GlareEnabled = glare;

            float gStr = yc.GlareStrength;
            if (ImGui.SliderFloat("Glare Strength", ref gStr, 0.0f, 1.0f))
                yc.GlareStrength = gStr;
        }

        if (ImGui.CollapsingHeader("5. Color Grading & Display Transform"))
        {
            string[] tmNames = ["ACES", "AgX", "Neutral", "Linear"];
            int tm = yc.TonemapMode;
            if (ImGui.Combo("Display Transform", ref tm, tmNames, tmNames.Length))
            {
                yc.TonemapMode = tm;
                sky.Config.ToneMapper = (ToneMapperMode)tm;
            }

            float sat = yc.Saturation;
            if (ImGui.SliderFloat("Saturation", ref sat, 0.5f, 2.0f))
                yc.Saturation = sat;

            float con = yc.Contrast;
            if (ImGui.SliderFloat("Contrast", ref con, 0.5f, 2.0f))
                yc.Contrast = con;

            bool dither = yc.DitherEnabled;
            if (ImGui.Checkbox("Film Dither", ref dither))
                yc.DitherEnabled = dither;
        }
    }
}
