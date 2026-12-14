# PmndrsSky — Single-Project C# + Vortice.Vulkan + SDL3 + ImGui + GLSL Port

Complete single-project C# & `#version 450` GLSL port of [pmndrs/sky](https://github.com/pmndrs/sky) and [nathan-hekman/html-water-effect](https://github.com/nathan-hekman/html-water-effect) built on **.NET 10**, **Vortice.Vulkan 3.4** (Vulkan 1.3 Dynamic Rendering & Synchronization2), **Vortice.VulkanMemoryAllocator (VMA)**, **SDL3 (`ppy.SDL3-CS`)**, **Dear ImGui (`ImGui.NET`)**, and runtime GLSL compilation via **Vortice.ShaderCompiler (`shaderc`)**.

## Single-Project Structure (`PmndrsSky.csproj`)

- `Framework/` — SDL3 window/input host, Vulkan 1.3 device & swapchain, VMA buffer/image wrappers, `ShaderCompilerHelper` (`#include` -> SPIR-V), and `ImGuiController`.
- `Core/` — Physical atmosphere parameters (`Earth`, `Mars`, `Titan`), LUT quality tiers, NOAA `SolarPosition`, CPU `SunTransmittance`, and `SkyGrade` keyframed 3D grading tables (`BlueNight`, `Storybook`).
- `Stars/` — Equatorial/sidereal transforms (`Celestial`), 9,034-star catalog (`StarCatalog`), and `MilkyWayGenerator` (1024x512 RGBA16F).
- `Sky/` — `SkySystem`, `SkyConfig`, `SkyUniforms`, and `VulkanPipelineUtils` driving Transmittance, Multi-Scatter, SkyView, 3D Aerial Perspective Froxel LUT, SkyCube + PMREM mip/FIS/integration, Starfield PSF sprites, Shadow Deficit light shafts, Haze/Height Fog post-processing, and ACES/AgX/Neutral/Linear tonemapping + Jimenez 2014 dither.
- `Water/` — `WaterOceanDemo`, `WaterConfig`, and `WaterUniforms` implementing a 6-cascade 256x256 Tessendorf JONSWAP/Pierson-Moskowitz/Phillips IFFT wave simulation, 1024x1024 ping-pong world-space foam clipmaps, LEAN glitter shading, 160km CDLOD quadtree mesh with reverse-Z depth & 4x MSAA, 2-layer anti-aliased clouds + Hillaire sky, compute bloom, and AgX tonemapping.
- `Demos/` — Full unified port of all 16 `@pmndrs/sky` demo scenes plus Demo 17 (`HtmlWaterEffect`) in a single demo switcher (`DemoId`, `DemoScenes`, `MeshPrimitives`, `OrbitFlyCamera`, `PlanetFlightControls`, `SkyEditorUI`, `Program`):
  - **01/02/C1/React**: Baked Sky & PBR/Mirror Spheres
  - **03/C2**: Aerial-Perspective Terrain Cones (1.5 km..50 km)
  - **04**: Live Sky (continuous time-of-day rebake)
  - **05/C3**: Planet-Scale (6,360 km sphere, surface landmarks, 25 m..500 km flight controls)
  - **07**: Space-to-Ground Cinematic Descent (400 km -> 300 m exponential ease & altitude exposure)
  - **14**: Moonlit Night, Milky Way, 40 Horizon Ridges & Foreground Trees/Rocks
  - **15**: Grounded Skybox (lower-hemisphere deformation + optional mirror floor)
  - **22**: Shadowed Haze Volumetric Light Shafts (1 km sphere + tower monoliths)
  - **24**: Analytic Sky-Coloured Height Fog
  - **25/C6**: Ghibli Countryside + Keyframe `SkyGrade` Editor
  - **C4**: Paris City Scale (~2 km grid + central lattice spire)
  - **Fuji**: Sagami Bay Water Plane + Mt. Fuji Heightfield + Coastal Ridges + Enoshima
  - **10..13**: Transmittance, Multi-Scatter, Sky-View, and 3D Aerial Perspective LUT Visualizers
  - **17 (HtmlWaterEffect)**: 6-Cascade IFFT Ocean + Clipmap Foam + CDLOD 160km Mesh + 2-Layer AA Clouds + AgX Bloom
  - **18 (WebGpuAtmosphere)**: JolifantoBambla webgpu-sky-atmosphere dual-sun Hillaire model + PBR reference spheres
  - **19 (YiskyHillaireSky)**: yisky hillaire-sky-webgpu with volumetric clouds, auto-exposure, bloom, glare & grading
- `Shaders/` — Pure `#version 450` GLSL shaders (`common/`, `luts/`, `sky/`, `pmrem/`, `scene/`, `post/`, `water/`, `imgui/`).

## Build & Run

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and a Vulkan 1.3 capable GPU driver:

```bash
dotnet restore PmndrsSky.sln
dotnet build PmndrsSky.sln
dotnet run --project PmndrsSky.csproj
```

## Controls

- **Mouse Drag**: Orbit / Look (Middle-drag or Shift+Drag pans in Orbit mode)
- **Mouse Wheel**: Zoom / Adjust radial altitude (`PlanetFlight`) / Fly speed (`FreeFly`)
- **W / A / S / D / Q / E**: Move camera or target (**Shift** for boost)
- **1..9 / [ / ]**: Switch between translated demos
- **Space**: Play / Pause sun cycle
- **H**: Toggle Dear ImGui studio panel

##UPDATE
已将 nathan-hekman/html-water-effect 完整迁移至当前单工程（C# + Vortice.Vulkan + SDL3 + ImGui + GLSL #version 450）中，
并作为第 17 个独立场景接入统一 Demo 切换器（包含 6 级 256×256 Tessendorf IFFT 海浪、
世界空间泡沫 Clipmap、160km CDLOD 四叉树网格、双层云与 Hillaire 大气、Compute Bloom 与 AgX 色调映射，以及对应的 ImGui 海洋参数与预设面板）。
已完成全部 33 个 C# 文件与 56 个 GLSL #version 450 着色器的静态一致性校验，同时网页代码浏览器的编译与静态检查均已通过
