using System.Numerics;
using Vortice.Vulkan;
using PmndrsSky.Core;
using PmndrsSky.Stars;
using static Vortice.Vulkan.Vulkan;

namespace PmndrsSky.Sky;

public enum LutViewKind
{
    None = 0,
    Transmittance = 1,
    MultiScatter = 2,
    SkyView = 3,
    AerialPerspectiveRgb = 4,
    AerialPerspectiveAlpha = 5
}

public sealed unsafe class SkySystem : IDisposable
{
    public const VkFormat HdrFormat = VkFormat.R16G16B16A16Sfloat;
    public const VkFormat DepthFormat = VkFormat.D32Sfloat;

    private readonly GraphicsDevice _device;
    private readonly ShaderCompilerHelper _compiler;

    public SkyConfig Config { get; } = new();
    public AtmosphereParams Atmosphere { get; private set; }
    private Vector3 _baseMieScattering;
    private Vector3 _baseMieExtinction;
    private Vector3 _baseMieAbsorption;

    public LutResolutions Resolutions { get; private set; }
    public SkyGrade? ActiveGrade { get; private set; }
    private readonly SkyGradeBake _gradeBake = new();

    // Computed Celestial & Lighting state
    public Vector3 SunDirection { get; private set; } = Vector3.Normalize(new Vector3(0.0f, 0.35f, -0.94f));
    public Vector3 SunLightColor { get; private set; } = Vector3.One;
    public float SunLightIntensity { get; private set; } = 1.0f;
    public float EvaluatedSunElevationDeg { get; private set; } = 15.0f;
    public float EvaluatedSunAzimuthDeg { get; private set; } = 180.0f;

    public Vector3 MoonDirection { get; private set; } = Vector3.Normalize(new Vector3(0.0f, -0.35f, 0.94f));
    public Vector3 MoonLightColor { get; private set; } = new(0.85f, 0.90f, 1.0f);
    public float MoonLightIntensity { get; private set; } = 0.0f;

    public Vector3 AmbientSkyColor { get; private set; } = SkyGrade.HexToLinear("#7088c0");
    public Vector3 AmbientGroundColor { get; private set; } = SkyGrade.HexToLinear("#121a2c");
    public float AmbientIntensity { get; private set; } = 0.0f;

    private Matrix4x4 _starOrientation = Matrix4x4.Identity;
    private Matrix4x4 _milkyWayMatrix = Matrix4x4.Identity;

    // Dirty flags matching SkyAtmosphereBaker
    private bool _atmosDirty = true;
    private bool _sunDirty = true;
    private bool _cubeDirty = true;
    private bool _gradeDirty = true;
    private float _lastSkyViewHeightKm = -1.0f;
    private float _lastCubeHeightKm = -1.0f;

    // GPU LUT & Sky Images
    private VulkanImage _transmittanceLut = null!;
    private VulkanImage _multiScatterLut = null!;
    private VulkanImage _skyViewLut = null!;
    private VulkanImage _aerialPerspectiveLut = null!;

    private VulkanImage _skyCube = null!;
    private VkImageView[] _skyCubeMipArrayViews = [];
    private const uint SkyCubeMips = 6; // 256, 128, 64, 32, 16, 8

    private VulkanImage _pmremCube = null!;
    private VkImageView[] _pmremMipArrayViews = [];
    public const int PmremSize = 128;
    public const uint PmremMipCount = 6; // 128, 64, 32, 16, 8, 4
    private static readonly float[] PmremRoughness = [0.0f, 0.16f, 0.34f, 0.54f, 0.76f, 1.0f];

    private VulkanImage _gradeColorizeTex = null!;
    private VulkanImage _gradeFillGainTex = null!;
    private VulkanImage _milkyWayTex = null!;
    private VulkanBuffer _starBuffer = null!;
    public int StarCount { get; private set; }

    // Offscreen HDR & Post-process targets (resized with swapchain)
    private VulkanImage? _shadowDeficitTex;
    private VulkanImage? _postHdrTex;
    private VkImageView _boundHdrSceneView;
    private VkImageView _boundDepthView;
    private VkImageView _boundShadowMapView;
    private uint _screenWidth;
    private uint _screenHeight;

    // UBOs
    private readonly VulkanBuffer _atmoUbo;
    private readonly VulkanBuffer _camUbo;
    private readonly VulkanBuffer _starUbo;
    private readonly VulkanBuffer _hazeUbo;
    private readonly VulkanBuffer _hazeShadowUbo;
    private readonly VulkanBuffer _fogUbo;

    // Compute Pipelines & Descriptor Sets
    private VkDescriptorSetLayout _transLayout, _msLayout, _svLayout, _apLayout, _cubeLayout, _pmremDownLayout, _pmremFisLayout, _pmremIntegLayout, _shadDefLayout;
    private VkPipelineLayout _transPipeLayout, _msPipeLayout, _svPipeLayout, _apPipeLayout, _cubePipeLayout, _pmremDownPipeLayout, _pmremFisPipeLayout, _pmremIntegPipeLayout, _shadDefPipeLayout;
    private VkPipeline _transPipe, _msPipe, _svPipe, _apPipe, _cubePipe, _pmremDownPipe, _pmremFisPipe, _pmremIntegPipe, _shadDefPipe;
    private VkDescriptorSet _transSet, _msSet, _svSet, _apSet, _cubeSet, _shadDefSet;
    private VkDescriptorSet[] _pmremDownSets = [];
    private VkDescriptorSet[] _pmremFisSets = [];
    private VkDescriptorSet[] _pmremIntegSets = [];

    // Graphics Pipelines & Descriptor Sets
    private VkDescriptorSetLayout _skyDomeLayout, _starLayout, _hazePostLayout, _fogPostLayout, _tonemapLayout, _lutViewerLayout;
    private VkPipelineLayout _skyDomePipeLayout, _starPipeLayout, _hazePostPipeLayout, _fogPostPipeLayout, _tonemapPipeLayout, _lutViewerPipeLayout;
    private VkPipeline _skyDomePipe, _starPipe, _hazePostPipe, _fogPostPipe, _tonemapPipe, _lutViewerPipe;
    private VkDescriptorSet _skyDomeSet, _starSet, _hazePostSet, _fogPostSet, _tonemapHazeInputSet, _tonemapRawInputSet;
    private VkDescriptorSet _lutTransSet, _lutMsSet, _lutSvSet, _lutApSet;

    public VulkanImage SkyCube => _skyCube;
    public VulkanImage PmremCube => _pmremCube;
    public VulkanBuffer AtmosphereUboBuffer => _atmoUbo;
    public VulkanImage? PostHdrTex => _postHdrTex;
    public int AerialPerspectiveDepthSlices => Resolutions.AerialPerspective.Depth;

    public SkySystem(GraphicsDevice device, ShaderCompilerHelper compiler, uint width, uint height)
    {
        _device = device;
        _compiler = compiler;

        Atmosphere = Presets.Get(Config.Preset);
        CaptureBaseMie();
        Resolutions = LutResolutions.FromQuality(Config.Quality);

        _atmoUbo = new VulkanBuffer(device, (uint)sizeof(AtmosphereUbo), VkBufferUsageFlags.UniformBuffer, true);
        _camUbo = new VulkanBuffer(device, (uint)sizeof(CameraUbo), VkBufferUsageFlags.UniformBuffer, true);
        _starUbo = new VulkanBuffer(device, (uint)sizeof(StarUbo), VkBufferUsageFlags.UniformBuffer, true);
        _hazeUbo = new VulkanBuffer(device, (uint)sizeof(HazeUbo), VkBufferUsageFlags.UniformBuffer, true);
        _hazeShadowUbo = new VulkanBuffer(device, (uint)sizeof(HazeShadowUbo), VkBufferUsageFlags.UniformBuffer, true);
        _fogUbo = new VulkanBuffer(device, (uint)sizeof(FogUbo), VkBufferUsageFlags.UniformBuffer, true);

        CreateStaticNightAssets();
        CreateGradeTextures();
        CreateLutTextures();
        CreateCubeAndPmremTextures();
        CreatePipelines();
        ResizeScreenTargets(width, height);
        UpdateCelestialState(0.0);
    }

    private void CaptureBaseMie()
    {
        _baseMieScattering = Atmosphere.MieScattering;
        _baseMieExtinction = Atmosphere.MieExtinction;
        _baseMieAbsorption = Atmosphere.MieAbsorption;
    }

    public void SetPreset(SkyPresetKind preset)
    {
        Config.Preset = preset;
        Atmosphere = Presets.Get(preset);
        CaptureBaseMie();
        ApplyTurbidity();
        _atmosDirty = true;
    }

    public void SetQuality(SkyQuality quality)
    {
        if (Config.Quality == quality) return;
        Config.Quality = quality;
        _device.WaitIdle();
        DisposeLutTextures();
        Resolutions = LutResolutions.FromQuality(quality);
        CreateLutTextures();
        BindLutDescriptorSets();
        _atmosDirty = true;
    }

    public void ApplyTurbidity()
    {
        float t = MathF.Max(0.0f, Config.Turbidity);
        Atmosphere.MieScattering = _baseMieScattering * t;
        Atmosphere.MieExtinction = _baseMieExtinction * t;
        Atmosphere.MieAbsorption = _baseMieAbsorption * t;
        _atmosDirty = true;
    }

    public void SetGradePreset(SkyGradePreset preset)
    {
        Config.GradePreset = preset;
        ActiveGrade = preset switch
        {
            SkyGradePreset.BlueNight => SkyGrade.CreateBlueNight(),
            SkyGradePreset.Storybook => SkyGrade.CreateStorybook(),
            _ => null
        };
        _gradeDirty = true;
        _cubeDirty = true;
    }

    public void MarkAtmosDirty() => _atmosDirty = true;
    public void MarkSunDirty() => _sunDirty = true;
    public void MarkCubeDirty() => _cubeDirty = true;
    public void MarkGradeDirty() { _gradeDirty = true; _cubeDirty = true; }

    private void CreateStaticNightAssets()
    {
        // Milky Way 1024x512 RGBA16F
        const int mwW = 1024, mwH = 512;
        ushort[] mwPixels = MilkyWayGenerator.GenerateRgba16F(mwW, mwH);
        _milkyWayTex = new VulkanImage(
            _device, mwW, mwH, 1, HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.TransferDst);
        _milkyWayTex.UploadData<ushort>(mwPixels, VkImageLayout.ShaderReadOnlyOptimal);

        // Star Catalog (9034 stars)
        StarInstanceData[] stars = StarCatalog.Generate(9000);
        StarCount = stars.Length;
        _starBuffer = VulkanBuffer.CreateDeviceLocal<StarInstanceData>(_device, stars, VkBufferUsageFlags.StorageBuffer);
    }

    private void CreateGradeTextures()
    {
        _gradeColorizeTex = new VulkanImage(
            _device, SkyGrade.AzimuthRes, SkyGrade.ElevationRes, SkyGrade.MaxGradeKeys,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.TransferDst,
            VkImageType.Image3D, VkImageViewType.Image3D);

        _gradeFillGainTex = new VulkanImage(
            _device, SkyGrade.AzimuthRes, SkyGrade.ElevationRes, SkyGrade.MaxGradeKeys,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.TransferDst,
            VkImageType.Image3D, VkImageViewType.Image3D);

        // Upload identity grade initially
        UploadGradeTables();
    }

    private void UploadGradeTables()
    {
        if (ActiveGrade != null)
        {
            ActiveGrade.Bake(_gradeBake);
        }
        else
        {
            Array.Clear(_gradeBake.ColorizeRgba16F);
            Array.Clear(_gradeBake.FillGainRgba16F);
            ushort oneHalf = BitConverter.HalfToUInt16Bits((Half)1.0f);
            for (int i = 3; i < _gradeBake.FillGainRgba16F.Length; i += 4)
                _gradeBake.FillGainRgba16F[i] = oneHalf;
        }

        _gradeColorizeTex.UploadData<ushort>(_gradeBake.ColorizeRgba16F, VkImageLayout.ShaderReadOnlyOptimal);
        _gradeFillGainTex.UploadData<ushort>(_gradeBake.FillGainRgba16F, VkImageLayout.ShaderReadOnlyOptimal);
        _gradeDirty = false;
    }

    private void CreateLutTextures()
    {
        _transmittanceLut = new VulkanImage(
            _device, (uint)Resolutions.Transmittance.Width, (uint)Resolutions.Transmittance.Height, 1,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);

        _multiScatterLut = new VulkanImage(
            _device, (uint)Resolutions.MultiScatter.Width, (uint)Resolutions.MultiScatter.Height, 1,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);

        _skyViewLut = new VulkanImage(
            _device, (uint)Resolutions.SkyView.Width, (uint)Resolutions.SkyView.Height, 1,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);

        _aerialPerspectiveLut = new VulkanImage(
            _device, (uint)Resolutions.AerialPerspective.Width, (uint)Resolutions.AerialPerspective.Height, (uint)Resolutions.AerialPerspective.Depth,
            HdrFormat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image3D, VkImageViewType.Image3D);

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        TransitionToShaderRead(cmd, _transmittanceLut);
        TransitionToShaderRead(cmd, _multiScatterLut);
        TransitionToShaderRead(cmd, _skyViewLut);
        TransitionToShaderRead(cmd, _aerialPerspectiveLut);
        _device.EndSingleTimeCommands(cmd);
    }

    private void CreateCubeAndPmremTextures()
    {
        uint cubeSize = (uint)Config.CubeSize;
        _skyCube = new VulkanImage(
            _device, cubeSize, cubeSize, 1, HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.ImageCube,
            SkyCubeMips, 6, VkImageCreateFlags.CubeCompatible);

        _skyCubeMipArrayViews = new VkImageView[SkyCubeMips];
        for (uint m = 0; m < SkyCubeMips; m++)
        {
            _skyCubeMipArrayViews[m] = _skyCube.CreateSubView(VkImageViewType.Image2DArray, m, 1, 0, 6);
        }

        _pmremCube = new VulkanImage(
            _device, PmremSize, PmremSize, 1, HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.ImageCube,
            PmremMipCount, 6, VkImageCreateFlags.CubeCompatible);

        _pmremMipArrayViews = new VkImageView[PmremMipCount];
        for (uint m = 0; m < PmremMipCount; m++)
        {
            _pmremMipArrayViews[m] = _pmremCube.CreateSubView(VkImageViewType.Image2DArray, m, 1, 0, 6);
        }

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        TransitionToShaderRead(cmd, _skyCube);
        TransitionToShaderRead(cmd, _pmremCube);
        _device.EndSingleTimeCommands(cmd);
    }

    private void TransitionToShaderRead(VkCommandBuffer cmd, VulkanImage img)
    {
        _device.TransitionImageLayout(
            cmd, img.Handle,
            VkImageLayout.Undefined, VkImageLayout.ShaderReadOnlyOptimal,
            0, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.AllCommands,
            img.AspectMask, 0, img.MipLevels, 0, img.ArrayLayers);
    }

    private void CreatePipelines()
    {
        // 1. Transmittance LUT
        _transLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _transPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _transLayout);
        _transPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "luts/transmittance_lut.comp", _transPipeLayout);
        _transSet = VulkanPipelineUtils.AllocateSet(_device, _transLayout);

        // 2. MultiScatter LUT
        _msLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _msPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _msLayout);
        _msPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "luts/multiscatter_lut.comp", _msPipeLayout);
        _msSet = VulkanPipelineUtils.AllocateSet(_device, _msLayout);

        // 3. SkyView LUT
        _svLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _svPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _svLayout);
        _svPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "luts/skyview_lut.comp", _svPipeLayout);
        _svSet = VulkanPipelineUtils.AllocateSet(_device, _svLayout);

        // 4. Aerial Perspective 3D LUT
        _apLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _apPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _apLayout);
        _apPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "luts/aerial_perspective_lut.comp", _apPipeLayout);
        _apSet = VulkanPipelineUtils.AllocateSet(_device, _apLayout);

        // 5. Sky Cube Bake
        _cubeLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(6, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(7, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _cubePipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _cubeLayout);
        _cubePipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "sky/sky_cube_bake.comp", _cubePipeLayout);
        _cubeSet = VulkanPipelineUtils.AllocateSet(_device, _cubeLayout);

        // 6. PMREM Downsample, FIS, Integrate
        _pmremDownLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _pmremDownPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _pmremDownLayout, (uint)sizeof(PmremDownsamplePush), VkShaderStageFlags.Compute);
        _pmremDownPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "pmrem/pmrem_downsample.comp", _pmremDownPipeLayout);

        _pmremFisLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _pmremFisPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _pmremFisLayout, (uint)sizeof(PmremFisPush), VkShaderStageFlags.Compute);
        _pmremFisPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "pmrem/pmrem_fis.comp", _pmremFisPipeLayout);

        _pmremIntegLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _pmremIntegPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _pmremIntegLayout, (uint)sizeof(PmremIntegPush), VkShaderStageFlags.Compute);
        _pmremIntegPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "pmrem/pmrem_integrate.comp", _pmremIntegPipeLayout);

        _pmremDownSets = new VkDescriptorSet[SkyCubeMips - 1];
        for (int i = 0; i < _pmremDownSets.Length; i++)
        {
            _pmremDownSets[i] = VulkanPipelineUtils.AllocateSet(_device, _pmremDownLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, _pmremDownSets[i], 0, _skyCubeMipArrayViews[i], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, _pmremDownSets[i], 1, _skyCubeMipArrayViews[i + 1]);
        }

        _pmremFisSets = new VkDescriptorSet[4];
        for (int i = 0; i < 4; i++)
        {
            _pmremFisSets[i] = VulkanPipelineUtils.AllocateSet(_device, _pmremFisLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, _pmremFisSets[i], 0, _skyCube.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, _pmremFisSets[i], 1, _pmremMipArrayViews[i]);
        }

        _pmremIntegSets = new VkDescriptorSet[2];
        for (int i = 0; i < 2; i++)
        {
            _pmremIntegSets[i] = VulkanPipelineUtils.AllocateSet(_device, _pmremIntegLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, _pmremIntegSets[i], 0, _skyCubeMipArrayViews[4], _device.NearestClampSampler); // 16x16 source
            VulkanPipelineUtils.WriteStorageImage(_device, _pmremIntegSets[i], 1, _pmremMipArrayViews[4 + i]);
        }

        // 7. Shadow Deficit (Light Shafts) Compute
        _shadDefLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _shadDefPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _shadDefLayout);
        _shadDefPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "post/shadow_deficit.comp", _shadDefPipeLayout);
        _shadDefSet = VulkanPipelineUtils.AllocateSet(_device, _shadDefLayout);

        // 8. Sky Dome Graphics
        _skyDomeLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(6, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(7, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(8, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _skyDomePipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _skyDomeLayout);
        _skyDomePipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "sky/sky_dome.vert", "sky/sky_dome.frag",
            _skyDomePipeLayout, HdrFormat, DepthFormat, depthTest: true, depthWrite: false, depthCompare: VkCompareOp.LessOrEqual);
        _skyDomeSet = VulkanPipelineUtils.AllocateSet(_device, _skyDomeLayout);

        // 9. Starfield Graphics (Additive PSF sprites)
        _starLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Vertex),
            VulkanPipelineUtils.Binding(6, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Vertex));
        _starPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _starLayout);
        _starPipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "sky/stars.vert", "sky/stars.frag",
            _starPipeLayout, HdrFormat, DepthFormat, depthTest: true, depthWrite: false, depthCompare: VkCompareOp.LessOrEqual, additiveBlend: true);
        _starSet = VulkanPipelineUtils.AllocateSet(_device, _starLayout);

        // 10. Haze Post-Process
        _hazePostLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(6, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(7, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(8, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(9, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(10, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _hazePostPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _hazePostLayout);
        _hazePostPipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "post/fullscreen.vert", "post/haze_post.frag", _hazePostPipeLayout, HdrFormat);
        _hazePostSet = VulkanPipelineUtils.AllocateSet(_device, _hazePostLayout);

        // 11. Fog Post-Process
        _fogPostLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _fogPostPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _fogPostLayout);
        _fogPostPipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "post/fullscreen.vert", "post/fog_post.frag", _fogPostPipeLayout, HdrFormat);
        _fogPostSet = VulkanPipelineUtils.AllocateSet(_device, _fogPostLayout);

        // 12. Tonemap + Dither Output
        _tonemapLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _tonemapPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _tonemapLayout, (uint)sizeof(TonemapPush), VkShaderStageFlags.Fragment);
        _tonemapPipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "post/fullscreen.vert", "post/tonemap_dither.frag", _tonemapPipeLayout, _device.Swapchain.Format);
        _tonemapHazeInputSet = VulkanPipelineUtils.AllocateSet(_device, _tonemapLayout);
        _tonemapRawInputSet = VulkanPipelineUtils.AllocateSet(_device, _tonemapLayout);

        // 13. LUT Viewer (Demos 10-13)
        _lutViewerLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _lutViewerPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _lutViewerLayout, (uint)sizeof(LutViewerPush), VkShaderStageFlags.Fragment);
        _lutViewerPipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler, "post/fullscreen.vert", "post/lut_viewer.frag", _lutViewerPipeLayout, _device.Swapchain.Format);
        _lutTransSet = VulkanPipelineUtils.AllocateSet(_device, _lutViewerLayout);
        _lutMsSet = VulkanPipelineUtils.AllocateSet(_device, _lutViewerLayout);
        _lutSvSet = VulkanPipelineUtils.AllocateSet(_device, _lutViewerLayout);
        _lutApSet = VulkanPipelineUtils.AllocateSet(_device, _lutViewerLayout);

        BindLutDescriptorSets();
    }

    private void BindLutDescriptorSets()
    {
        VulkanPipelineUtils.WriteUniformBuffer(_device, _transSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteStorageImage(_device, _transSet, 1, _transmittanceLut.View);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _msSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _msSet, 1, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _msSet, 2, _multiScatterLut.View);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _svSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _svSet, 1, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _svSet, 2, _multiScatterLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _svSet, 3, _skyViewLut.View);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _apSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _apSet, 1, _camUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _apSet, 2, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _apSet, 3, _multiScatterLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _apSet, 4, _aerialPerspectiveLut.View);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _cubeSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 1, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 2, _multiScatterLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 3, _skyViewLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 4, _gradeColorizeTex.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 5, _gradeFillGainTex.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _cubeSet, 6, _milkyWayTex.View, _device.LinearRepeatSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _cubeSet, 7, _skyCubeMipArrayViews[0]);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _skyDomeSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _skyDomeSet, 1, _camUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 2, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 3, _multiScatterLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 4, _skyViewLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 5, _gradeColorizeTex.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 6, _gradeFillGainTex.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 7, _milkyWayTex.View, _device.LinearRepeatSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyDomeSet, 8, _skyCube.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteUniformBuffer(_device, _starSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _starSet, 1, _starUbo);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _starSet, 2, _starBuffer);
        VulkanPipelineUtils.WriteCombinedImage(_device, _starSet, 3, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _starSet, 4, _skyViewLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _starSet, 5, _gradeColorizeTex.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _starSet, 6, _gradeFillGainTex.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteCombinedImage(_device, _lutTransSet, 0, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _lutTransSet, 1, _aerialPerspectiveLut.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteCombinedImage(_device, _lutMsSet, 0, _multiScatterLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _lutMsSet, 1, _aerialPerspectiveLut.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteCombinedImage(_device, _lutSvSet, 0, _skyViewLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _lutSvSet, 1, _aerialPerspectiveLut.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteCombinedImage(_device, _lutApSet, 0, _transmittanceLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _lutApSet, 1, _aerialPerspectiveLut.View, _device.LinearClampSampler);

        if (_boundHdrSceneView != VkImageView.Null)
        {
            BindSceneTargets(_boundHdrSceneView, _boundDepthView, _boundShadowMapView);
        }
    }

    public void BindSceneTargets(VkImageView hdrSceneView, VkImageView depthView, VkImageView shadowMapView)
    {
        _boundHdrSceneView = hdrSceneView;
        _boundDepthView = depthView;
        _boundShadowMapView = shadowMapView;

        if (_shadowDeficitTex != null)
        {
            VulkanPipelineUtils.WriteUniformBuffer(_device, _shadDefSet, 0, _atmoUbo);
            VulkanPipelineUtils.WriteUniformBuffer(_device, _shadDefSet, 1, _hazeShadowUbo);
            VulkanPipelineUtils.WriteCombinedImage(_device, _shadDefSet, 2, depthView, _device.NearestClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _shadDefSet, 3, _transmittanceLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _shadDefSet, 4, shadowMapView, _device.ShadowCompareSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, _shadDefSet, 5, _shadowDeficitTex.View);

            VulkanPipelineUtils.WriteUniformBuffer(_device, _hazePostSet, 0, _atmoUbo);
            VulkanPipelineUtils.WriteUniformBuffer(_device, _hazePostSet, 1, _hazeUbo);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 2, hdrSceneView, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 3, depthView, _device.NearestClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 4, _aerialPerspectiveLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 5, _transmittanceLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 6, _multiScatterLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 7, _gradeColorizeTex.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 8, _gradeFillGainTex.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 9, _skyCube.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, _hazePostSet, 10, _shadowDeficitTex.View, _device.LinearClampSampler);
        }

        VulkanPipelineUtils.WriteUniformBuffer(_device, _fogPostSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _fogPostSet, 1, _fogUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _fogPostSet, 2, hdrSceneView, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _fogPostSet, 3, depthView, _device.NearestClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _fogPostSet, 4, _skyCube.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _fogPostSet, 5, _pmremCube.View, _device.LinearClampSampler);

        VulkanPipelineUtils.WriteCombinedImage(_device, _tonemapRawInputSet, 0, hdrSceneView, _device.LinearClampSampler);
    }

    public void ResizeScreenTargets(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (_screenWidth == width && _screenHeight == height && _postHdrTex != null) return;

        _screenWidth = width;
        _screenHeight = height;

        _shadowDeficitTex?.Dispose();
        _postHdrTex?.Dispose();

        uint halfW = Math.Max(1, width / 2);
        uint halfH = Math.Max(1, height / 2);
        _shadowDeficitTex = new VulkanImage(
            _device, halfW, halfH, 1, HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);

        _postHdrTex = new VulkanImage(
            _device, width, height, 1, HdrFormat,
            VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.Sampled);

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        TransitionToShaderRead(cmd, _shadowDeficitTex);
        TransitionToShaderRead(cmd, _postHdrTex);
        _device.EndSingleTimeCommands(cmd);

        VulkanPipelineUtils.WriteCombinedImage(_device, _tonemapHazeInputSet, 0, _postHdrTex.View, _device.LinearClampSampler);
    }

    public void UpdateCelestialState(double totalSeconds, float cameraAltitudeM = 2.0f)
    {
        float elev, azim;
        if (Config.ManualSun)
        {
            elev = Config.ManualElevationDeg;
            azim = Config.ManualAzimuthDeg;
        }
        else
        {
            (elev, azim) = SolarPosition.Compute(Config.TimeOfDay, Config.DayOfYear, Config.Latitude);
        }

        EvaluatedSunElevationDeg = elev;
        EvaluatedSunAzimuthDeg = azim;

        Vector3 newSun = SolarPosition.DirectionFromElevationAzimuth(elev, azim, Config.NorthHeadingDeg);
        if (Vector3.DistanceSquared(newSun, SunDirection) > 1e-8f)
        {
            SunDirection = newSun;
            _sunDirty = true;
        }

        // Starfield & Milky Way orientation
        double lst = SolarPosition.LocalSiderealTime(Config.TimeOfDay, Config.DayOfYear);
        _starOrientation = Celestial.CelestialOrientation(Config.Latitude, (float)lst, Config.NorthHeadingDeg);
        _milkyWayMatrix = Celestial.WorldToGalactic(_starOrientation);

        // Moon direction (Rodrigues rotation around sun x up)
        if (Config.MoonFollowSun)
        {
            float angle = Config.MoonPhase * MathF.PI * 2.0f;
            Vector3 k = new(-SunDirection.Z, 0.0f, SunDirection.X);
            float kLen = k.Length();
            k = kLen < 1e-6f ? Vector3.UnitX : k / kLen;
            float c = MathF.Cos(angle);
            float s = MathF.Sin(angle);
            MoonDirection = Vector3.Normalize(SunDirection * c + Vector3.Cross(k, SunDirection) * s + k * Vector3.Dot(k, SunDirection) * (1.0f - c));
        }
        else
        {
            MoonDirection = SolarPosition.DirectionFromElevationAzimuth(
                Config.MoonManualElevationDeg, Config.MoonManualAzimuthDeg, Config.NorthHeadingDeg);
        }

        // Physical Sun Light (SunTransmittance CPU twin)
        float altKm = MathF.Max(0.0f, cameraAltitudeM * 0.001f);
        float elevRad = MathF.Asin(Math.Clamp(SunDirection.Y, -1.0f, 1.0f));
        float discRad = Config.SunDiscAngularDiameterDeg * (MathF.PI / 180.0f) * 0.5f;
        float r = MathF.Min(Atmosphere.BottomRadius + altKm, Atmosphere.TopRadius);
        float horizonRad = MathF.Asin(SunTransmittance.HorizonCosZenith(r, Atmosphere.BottomRadius));
        float sunFade = SunTransmittance.SunDiscVisibleFraction(elevRad - horizonRad, discRad);

        Vector3 T = sunFade > 0.0f
            ? SunTransmittance.ComputeToSun(altKm, MathF.Sin(MathF.Max(elevRad, horizonRad + 1e-4f)), Atmosphere)
            : Vector3.Zero;
        float peak = MathF.Max(T.X, MathF.Max(T.Y, T.Z));
        Vector3 sunTint = peak > 0.0f ? T / peak : Vector3.One;
        SunLightColor = sunTint * Config.SunColor;
        SunLightIntensity = Config.SunLightIntensity * Config.Exposure * peak * sunFade;

        // Physical Moon Light
        float moonElevRad = MathF.Asin(Math.Clamp(MoonDirection.Y, -1.0f, 1.0f));
        float moonDiscRad = Config.MoonDiscAngularDiameterDeg * (MathF.PI / 180.0f) * 0.5f;
        float moonVis = SunTransmittance.SunDiscVisibleFraction(moonElevRad - horizonRad, moonDiscRad);
        float phaseBright = Config.MoonPhaseShading
            ? MathF.Pow((1.0f - MathF.Cos(Config.MoonPhase * MathF.PI * 2.0f)) * 0.5f, 2.0f)
            : 1.0f;
        MoonLightColor = Config.MoonColor;
        MoonLightIntensity = Config.MoonEnabled ? Config.MoonLightIntensity * moonVis * phaseBright : 0.0f;

        // Grade & Ambient evaluation
        SkyGradeEvaluation? gradeEval = ActiveGrade?.Evaluate(elev);
        if (gradeEval is { Ambient: { } gradeAmb })
        {
            AmbientSkyColor = gradeAmb.Color;
            AmbientGroundColor = gradeAmb.GroundColor;
            AmbientIntensity = gradeAmb.Intensity;
        }
        else
        {
            // Default gentle twilight/night blue ambient fill when sun dips below 3 deg
            float t = Math.Clamp((elev - (-6.0f)) / (3.0f - (-6.0f)), 0.0f, 1.0f);
            t = t * t * (3.0f - 2.0f * t);
            AmbientSkyColor = SkyGrade.HexToLinear("#7088c0");
            AmbientGroundColor = SkyGrade.HexToLinear("#121a2c");
            AmbientIntensity = 0.35f * (1.0f - t);
        }

        // Camera altitude check for SkyView / Cube dirty
        float viewHeightKm = Atmosphere.BottomRadius + altKm;
        if (_lastSkyViewHeightKm < 0.0f || MathF.Abs(viewHeightKm - _lastSkyViewHeightKm) > MathF.Max(0.1f, altKm * 0.02f))
        {
            _sunDirty = true;
        }
        if (_lastCubeHeightKm < 0.0f || MathF.Abs(viewHeightKm - _lastCubeHeightKm) > MathF.Max(0.1f, altKm * 0.02f))
        {
            _cubeDirty = true;
        }

        // Upload AtmosphereUbo
        float halfAngle = discRad;
        float innerAngle = halfAngle * (1.0f - Math.Clamp(Config.SunDiscEdgeSoftness, 0.0f, 0.99f));
        float moonHalfAngle = moonDiscRad;

        float[] gm = gradeEval?.Matrix3x3RowMajor ?? [1, 0, 0, 0, 1, 0, 0, 0, 1];
        Matrix4x4 gradeMat = new(
            gm[0], gm[3], gm[6], 0,
            gm[1], gm[4], gm[7], 0,
            gm[2], gm[5], gm[8], 0,
            0, 0, 0, 1);

        var ubo = new AtmosphereUbo
        {
            RayleighScattering_RayleighExpScale = new Vector4(Atmosphere.RayleighScattering, Atmosphere.RayleighDensityExpScale),
            MieScattering_MiePhaseG = new Vector4(Atmosphere.MieScattering, Atmosphere.MiePhaseG),
            MieExtinction_MieExpScale = new Vector4(Atmosphere.MieExtinction, Atmosphere.MieDensityExpScale),
            MieAbsorption_BottomRadius = new Vector4(Atmosphere.MieAbsorption, Atmosphere.BottomRadius),
            AbsorptionExtinction_TopRadius = new Vector4(Atmosphere.AbsorptionExtinction, Atmosphere.TopRadius),
            GroundAlbedo_MultiScatterFactor = new Vector4(Atmosphere.GroundAlbedo, Atmosphere.MultiScatteringFactor),
            AbsorptionTent = new Vector4(
                Atmosphere.AbsorptionDensity0LayerWidth,
                Atmosphere.AbsorptionDensity0ConstantTerm,
                Atmosphere.AbsorptionDensity0LinearTerm,
                Atmosphere.AbsorptionDensity1ConstantTerm),
            AbsorptionTentExtra = new Vector4(
                Atmosphere.AbsorptionDensity1LinearTerm,
                Config.Exposure,
                viewHeightKm,
                Config.MirrorBelowHorizon ? 1.0f : 0.0f),

            SunDirection_SunDiscCos = new Vector4(SunDirection, MathF.Cos(halfAngle)),
            SunColor_SunDiscCosInner = new Vector4(Config.SunColor, MathF.Cos(innerAngle)),
            SunDiscParams = new Vector4(
                Config.SunDiscVisible ? 1.0f : 0.0f,
                Config.SunDiscIntensity,
                1.0f,
                ActiveGrade != null ? 1.0f : 0.0f),
            UpVector_GradeW = new Vector4(Vector3.UnitY, gradeEval?.W ?? (0.5f / SkyGrade.MaxGradeKeys)),

            SkyLuminanceFactor_MilkyWayIntensity = new Vector4(
                Config.SkyLuminanceFactor,
                Config.StarsEnabled ? Config.MilkyWayIntensity : 0.0f),
            MoonDirection_MoonDiscCos = new Vector4(MoonDirection, MathF.Cos(moonHalfAngle)),
            MoonColor_MoonIntensity = new Vector4(Config.MoonColor, Config.MoonDiscIntensity),
            MoonFlags = new Vector4(
                Config.MoonEnabled ? 1.0f : 0.0f,
                1.0f,
                Config.MoonPhase,
                Config.MoonPhaseShading ? 1.0f : 0.0f),
            NightParams = new Vector4(
                Config.MoonDaylightFade ? 1.0f : 0.0f,
                Config.MilkyWayContrast,
                cameraAltitudeM,
                (float)totalSeconds),

            GradeMatrix = gradeMat,
            MilkyWayMatrix = _milkyWayMatrix
        };
        _atmoUbo.Write(ubo);

        if (_gradeDirty)
        {
            UploadGradeTables();
        }
    }

    public void UpdateCameraAndBake(
        VkCommandBuffer cmd,
        in Matrix4x4 invProj,
        in Matrix4x4 cameraWorld,
        in Vector3 cameraPosM,
        float nearPlane,
        float farPlane,
        bool forceAerialPerspectiveLut = false)
    {
        Vector3 camPosKm = new(
            cameraPosM.X * 0.001f,
            Atmosphere.BottomRadius + cameraPosM.Y * 0.001f,
            cameraPosM.Z * 0.001f);

        var camUbo = new CameraUbo
        {
            InvProj = invProj,
            CameraWorld = cameraWorld,
            CameraPosKm_KmPerSlice = new Vector4(camPosKm, Resolutions.AerialPerspective.KmPerSlice),
            DepthParams = new Vector4(nearPlane, farPlane, Config.ApDistanceScale, Config.HazeStrength)
        };
        _camUbo.Write(camUbo);

        // 1. Dirty-driven LUT + SkyCube + PMREM bakes
        bool skyDirty = _atmosDirty || _sunDirty;
        if (_atmosDirty)
        {
            DispatchLut(cmd, _transmittanceLut, _transPipe, _transPipeLayout, _transSet,
                (uint)Resolutions.Transmittance.Width, (uint)Resolutions.Transmittance.Height, 1);
            DispatchLut(cmd, _multiScatterLut, _msPipe, _msPipeLayout, _msSet,
                (uint)Resolutions.MultiScatter.Width, (uint)Resolutions.MultiScatter.Height, 1);
            DispatchLut(cmd, _skyViewLut, _svPipe, _svPipeLayout, _svSet,
                (uint)Resolutions.SkyView.Width, (uint)Resolutions.SkyView.Height, 1);
        }
        else if (_sunDirty)
        {
            DispatchLut(cmd, _skyViewLut, _svPipe, _svPipeLayout, _svSet,
                (uint)Resolutions.SkyView.Width, (uint)Resolutions.SkyView.Height, 1);
        }

        if (skyDirty)
        {
            _lastSkyViewHeightKm = Atmosphere.BottomRadius + MathF.Max(0.0f, cameraPosM.Y * 0.001f);
        }

        if (_atmosDirty || _sunDirty || _cubeDirty)
        {
            BakeSkyCubeAndPmrem(cmd);
            _lastCubeHeightKm = Atmosphere.BottomRadius + MathF.Max(0.0f, cameraPosM.Y * 0.001f);
        }

        _atmosDirty = false;
        _sunDirty = false;
        _cubeDirty = false;

        // 2. Per-frame 3D Aerial Perspective Froxel LUT
        if (Config.PostMode == PostProcessMode.AerialPerspectiveHaze || forceAerialPerspectiveLut)
        {
            _device.TransitionImageLayout(
                cmd, _aerialPerspectiveLut.Handle,
                VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.FragmentShader, VkPipelineStageFlags2.ComputeShader);

            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _apPipe);
            VkDescriptorSet set = _apSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _apPipeLayout, 0, 1, &set, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd,
                ((uint)Resolutions.AerialPerspective.Width + 7) / 8,
                ((uint)Resolutions.AerialPerspective.Height + 7) / 8,
                (uint)Resolutions.AerialPerspective.Depth);

            _device.TransitionImageLayout(
                cmd, _aerialPerspectiveLut.Handle,
                VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader);
        }
    }

    private void DispatchLut(
        VkCommandBuffer cmd,
        VulkanImage img,
        VkPipeline pipe,
        VkPipelineLayout layout,
        VkDescriptorSet set,
        uint w, uint h, uint d)
    {
        _device.TransitionImageLayout(
            cmd, img.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, pipe);
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, layout, 0, 1, &set, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, (w + 7) / 8, (h + 7) / 8, d);

        _device.TransitionImageLayout(
            cmd, img.Handle,
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands);
    }

    private void BakeSkyCubeAndPmrem(VkCommandBuffer cmd)
    {
        uint cubeSize = (uint)Config.CubeSize;

        // Bake mip 0 of SkyCube
        _device.TransitionImageLayout(
            cmd, _skyCube.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 6);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _cubePipe);
        VkDescriptorSet cSet = _cubeSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _cubePipeLayout, 0, 1, &cSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, (cubeSize + 7) / 8, (cubeSize + 7) / 8, 6);

        _device.TransitionImageLayout(
            cmd, _skyCube.Handle,
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 6);

        // Downsample mips 1..5 of SkyCube
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _pmremDownPipe);
        uint mipDim = cubeSize;
        for (uint m = 1; m < SkyCubeMips; m++)
        {
            mipDim = Math.Max(1, mipDim / 2);
            _device.TransitionImageLayout(
                cmd, _skyCube.Handle,
                VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, m, 1, 0, 6);

            var push = new PmremDownsamplePush { DstSize = mipDim };
            _device.DeviceApi.vkCmdPushConstants(cmd, _pmremDownPipeLayout, VkShaderStageFlags.Compute, 0, (uint)sizeof(PmremDownsamplePush), &push);
            VkDescriptorSet dSet = _pmremDownSets[m - 1];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _pmremDownPipeLayout, 0, 1, &dSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (mipDim + 7) / 8, (mipDim + 7) / 8, 6);

            _device.TransitionImageLayout(
                cmd, _skyCube.Handle,
                VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, m, 1, 0, 6);
        }

        // Prefilter PMREM levels 0..3 using Filtered Importance Sampling (FIS)
        _device.TransitionImageLayout(
            cmd, _pmremCube.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, PmremMipCount, 0, 6);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _pmremFisPipe);
        float lodBias = 0.5f * MathF.Log2((cubeSize * cubeSize) / 64.0f);
        for (uint m = 0; m < 4; m++)
        {
            uint outSize = (uint)(PmremSize >> (int)m);
            var fisPush = new PmremFisPush
            {
                OutSize = outSize,
                Samples = 64,
                Roughness = PmremRoughness[m],
                LodBias = lodBias
            };
            _device.DeviceApi.vkCmdPushConstants(cmd, _pmremFisPipeLayout, VkShaderStageFlags.Compute, 0, (uint)sizeof(PmremFisPush), &fisPush);
            VkDescriptorSet fSet = _pmremFisSets[m];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _pmremFisPipeLayout, 0, 1, &fSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (outSize + 7) / 8, (outSize + 7) / 8, 6);
        }

        // Prefilter PMREM levels 4..5 using shared-memory exhaustive GGX integration
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _pmremIntegPipe);
        uint srcMip4Size = cubeSize >> 4;
        for (uint m = 4; m < PmremMipCount; m++)
        {
            uint outSize = (uint)(PmremSize >> (int)m);
            var integPush = new PmremIntegPush
            {
                OutSize = outSize,
                SrcSize = srcMip4Size,
                Roughness = PmremRoughness[m],
                Pad = 0.0f
            };
            _device.DeviceApi.vkCmdPushConstants(cmd, _pmremIntegPipeLayout, VkShaderStageFlags.Compute, 0, (uint)sizeof(PmremIntegPush), &integPush);
            VkDescriptorSet iSet = _pmremIntegSets[m - 4];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _pmremIntegPipeLayout, 0, 1, &iSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, outSize * outSize, 6, 1);
        }

        _device.TransitionImageLayout(
            cmd, _pmremCube.Handle,
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader,
            VkImageAspectFlags.Color, 0, PmremMipCount, 0, 6);
    }

    public void RenderSkyAndStars(
        VkCommandBuffer cmd,
        VkExtent2D extent,
        in Matrix4x4 viewProjNoTrans,
        float pixelRatio)
    {
        VkViewport viewport = new(0, 0, extent.width, extent.height, 0, 1);
        VkRect2D scissor = new(VkOffset2D.Zero, extent);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, viewport);
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, scissor);

        // Sky Dome
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _skyDomePipe);
        VkDescriptorSet skySet = _skyDomeSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _skyDomePipeLayout, 0, 1, &skySet, 0, null);
        _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);

        // Starfield PSF sprites
        if (Config.StarsEnabled && Config.StarIntensity > 0.0f)
        {
            var starUbo = new StarUbo
            {
                ViewProjNoTrans = viewProjNoTrans,
                StarOrientation = _starOrientation,
                StarParams = new Vector4(Config.StarIntensity, Config.StarSize, Config.StarMagContrast, Config.StarContrast),
                ScreenParams = new Vector4(extent.width, extent.height, Config.StarTwinkle, pixelRatio)
            };
            _starUbo.Write(starUbo);

            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _starPipe);
            VkDescriptorSet starSet = _starSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _starPipeLayout, 0, 1, &starSet, 0, null);
            _device.DeviceApi.vkCmdDraw(cmd, 6, (uint)StarCount, 0, 0);
        }
    }

    public void DispatchShadowDeficit(
        VkCommandBuffer cmd,
        in Matrix4x4 invProj,
        in Matrix4x4 cameraWorld,
        in Matrix4x4 lightViewProj,
        in Vector3 cameraPosM)
    {
        if (Config.PostMode != PostProcessMode.AerialPerspectiveHaze || !Config.ShadowedHazeShafts || _shadowDeficitTex == null)
            return;

        Vector3 camPosKm = new(cameraPosM.X * 0.001f, Atmosphere.BottomRadius + cameraPosM.Y * 0.001f, cameraPosM.Z * 0.001f);
        _hazeShadowUbo.Write(new HazeShadowUbo
        {
            InvProj = invProj,
            CameraWorld = cameraWorld,
            LightViewProj = lightViewProj,
            CameraPosKm_MaxDistM = new Vector4(camPosKm, Config.ShadowMarchMaxDistM),
            CameraPosWorld_Steps = new Vector4(cameraPosM, Config.ShadowMarchSteps)
        });

        _device.TransitionImageLayout(
            cmd, _shadowDeficitTex.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.FragmentShader, VkPipelineStageFlags2.ComputeShader);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _shadDefPipe);
        VkDescriptorSet set = _shadDefSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _shadDefPipeLayout, 0, 1, &set, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, (_shadowDeficitTex.Width + 7) / 8, (_shadowDeficitTex.Height + 7) / 8, 1);

        _device.TransitionImageLayout(
            cmd, _shadowDeficitTex.Handle,
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader);
    }

    public void RenderPostAndTonemap(
        VkCommandBuffer cmd,
        VkExtent2D extent,
        VkImageView swapchainTargetView,
        in Matrix4x4 invProj,
        in Matrix4x4 cameraWorld,
        in Vector3 cameraPosM)
    {
        bool usePost = Config.PostMode != PostProcessMode.None && _postHdrTex != null && _shadowDeficitTex != null;

        if (usePost)
        {
            _device.TransitionImageLayout(
                cmd, _postHdrTex!.Handle,
                VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.ColorAttachmentOptimal,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ColorAttachmentWrite,
                VkPipelineStageFlags2.FragmentShader, VkPipelineStageFlags2.ColorAttachmentOutput);

            VkRenderingAttachmentInfo postColorAtt = new()
            {
                imageView = _postHdrTex.View,
                imageLayout = VkImageLayout.ColorAttachmentOptimal,
                loadOp = VkAttachmentLoadOp.DontCare,
                storeOp = VkAttachmentStoreOp.Store
            };
            VkRenderingInfo postRenderInfo = new()
            {
                renderArea = new VkRect2D(VkOffset2D.Zero, extent),
                layerCount = 1,
                colorAttachmentCount = 1,
                pColorAttachments = &postColorAtt
            };

            _device.DeviceApi.vkCmdBeginRendering(cmd, &postRenderInfo);
            VkViewport viewport = new(0, 0, extent.width, extent.height, 0, 1);
            VkRect2D scissor = new(VkOffset2D.Zero, extent);
            _device.DeviceApi.vkCmdSetViewport(cmd, 0, viewport);
            _device.DeviceApi.vkCmdSetScissor(cmd, 0, scissor);

            if (Config.PostMode == PostProcessMode.AerialPerspectiveHaze)
            {
                Vector3 camPosKm = new(cameraPosM.X * 0.001f, Atmosphere.BottomRadius + cameraPosM.Y * 0.001f, cameraPosM.Z * 0.001f);
                _hazeUbo.Write(new HazeUbo
                {
                    InvProj = invProj,
                    CameraWorld = cameraWorld,
                    CameraPosKm_KmPerSlice = new Vector4(camPosKm, Resolutions.AerialPerspective.KmPerSlice),
                    HazeParams = new Vector4(Config.HazeStrength, (float)Config.HazePolicy, Config.ApDistanceScale, Resolutions.AerialPerspective.Depth),
                    BlendParams = new Vector4(Config.HazeAltStartKm, Config.HazeAltEndKm, Config.ShadowedHazeShafts ? 1.0f : 0.0f, 0.0f)
                });

                _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _hazePostPipe);
                VkDescriptorSet set = _hazePostSet;
                _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _hazePostPipeLayout, 0, 1, &set, 0, null);
                _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);
            }
            else
            {
                _fogUbo.Write(new FogUbo
                {
                    InvProj = invProj,
                    CameraWorld = cameraWorld,
                    FogParams = new Vector4(Config.FogDensity, Config.FogHeightFalloffM, Config.FogBaseHeightM, Config.FogMaxOpacity),
                    FogExtra = new Vector4(cameraPosM.Y, Config.FogNightBlur, Config.CubeSize, PmremMipCount - 1)
                });

                _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _fogPostPipe);
                VkDescriptorSet set = _fogPostSet;
                _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _fogPostPipeLayout, 0, 1, &set, 0, null);
                _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);
            }

            _device.DeviceApi.vkCmdEndRendering(cmd);

            _device.TransitionImageLayout(
                cmd, _postHdrTex.Handle,
                VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ColorAttachmentWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.FragmentShader);
        }

        // Final Tonemap + sRGB + Jimenez 2014 Dither pass to swapchain
        VkRenderingAttachmentInfo swapColorAtt = new()
        {
            imageView = swapchainTargetView,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.DontCare,
            storeOp = VkAttachmentStoreOp.Store
        };
        VkRenderingInfo swapRenderInfo = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &swapColorAtt
        };

        _device.DeviceApi.vkCmdBeginRendering(cmd, &swapRenderInfo);
        VkViewport vp = new(0, 0, extent.width, extent.height, 0, 1);
        VkRect2D sc = new(VkOffset2D.Zero, extent);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, vp);
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, sc);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _tonemapPipe);
        var tmPush = new TonemapPush
        {
            Exposure = Config.ToneMapExposure,
            ToneMapper = (int)Config.ToneMapper,
            DitherStrength = Config.DitherStrength,
            Bits = 8.0f
        };
        _device.DeviceApi.vkCmdPushConstants(cmd, _tonemapPipeLayout, VkShaderStageFlags.Fragment, 0, (uint)sizeof(TonemapPush), &tmPush);
        VkDescriptorSet tmSet = usePost ? _tonemapHazeInputSet : _tonemapRawInputSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _tonemapPipeLayout, 0, 1, &tmSet, 0, null);
        _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);
        _device.DeviceApi.vkCmdEndRendering(cmd);
    }

    public void RenderLutViewer(
        VkCommandBuffer cmd,
        VkExtent2D extent,
        VkImageView swapchainTargetView,
        LutViewKind kind,
        int sliceIndex,
        float gain = 1.0f)
    {
        VkRenderingAttachmentInfo swapColorAtt = new()
        {
            imageView = swapchainTargetView,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.DontCare,
            storeOp = VkAttachmentStoreOp.Store
        };
        VkRenderingInfo swapRenderInfo = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &swapColorAtt
        };

        _device.DeviceApi.vkCmdBeginRendering(cmd, &swapRenderInfo);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, new VkViewport(0, 0, extent.width, extent.height, 0, 1));
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, new VkRect2D(VkOffset2D.Zero, extent));

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _lutViewerPipe);

        int depth = Math.Max(1, Resolutions.AerialPerspective.Depth);
        float sliceW = (Math.Clamp(sliceIndex, 0, depth - 1) + 0.5f) / depth;
        int mode = kind switch
        {
            LutViewKind.AerialPerspectiveRgb => 1,
            LutViewKind.AerialPerspectiveAlpha => 2,
            _ => 0
        };
        var push = new LutViewerPush
        {
            Mode = mode,
            SliceW = sliceW,
            Exposure = gain,
            ApplySrgb = 1.0f
        };
        _device.DeviceApi.vkCmdPushConstants(cmd, _lutViewerPipeLayout, VkShaderStageFlags.Fragment, 0, (uint)sizeof(LutViewerPush), &push);

        VkDescriptorSet set = kind switch
        {
            LutViewKind.Transmittance => _lutTransSet,
            LutViewKind.MultiScatter => _lutMsSet,
            LutViewKind.SkyView => _lutSvSet,
            _ => _lutApSet
        };
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _lutViewerPipeLayout, 0, 1, &set, 0, null);
        _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);
        _device.DeviceApi.vkCmdEndRendering(cmd);
    }

    private void DisposeLutTextures()
    {
        _transmittanceLut?.Dispose();
        _multiScatterLut?.Dispose();
        _skyViewLut?.Dispose();
        _aerialPerspectiveLut?.Dispose();
    }

    public void Dispose()
    {
        _device.WaitIdle();

        _shadowDeficitTex?.Dispose();
        _postHdrTex?.Dispose();
        DisposeLutTextures();
        _skyCube?.Dispose();
        _pmremCube?.Dispose();
        _gradeColorizeTex?.Dispose();
        _gradeFillGainTex?.Dispose();
        _milkyWayTex?.Dispose();
        _starBuffer?.Dispose();

        _atmoUbo.Dispose();
        _camUbo.Dispose();
        _starUbo.Dispose();
        _hazeUbo.Dispose();
        _hazeShadowUbo.Dispose();
        _fogUbo.Dispose();

        var api = _device.DeviceApi;
        VkPipeline[] pipes = [_transPipe, _msPipe, _svPipe, _apPipe, _cubePipe, _pmremDownPipe, _pmremFisPipe, _pmremIntegPipe, _shadDefPipe, _skyDomePipe, _starPipe, _hazePostPipe, _fogPostPipe, _tonemapPipe, _lutViewerPipe];
        foreach (var p in pipes) if (p != VkPipeline.Null) api.vkDestroyPipeline(p);

        VkPipelineLayout[] pLayouts = [_transPipeLayout, _msPipeLayout, _svPipeLayout, _apPipeLayout, _cubePipeLayout, _pmremDownPipeLayout, _pmremFisPipeLayout, _pmremIntegPipeLayout, _shadDefPipeLayout, _skyDomePipeLayout, _starPipeLayout, _hazePostPipeLayout, _fogPostPipeLayout, _tonemapPipeLayout, _lutViewerPipeLayout];
        foreach (var l in pLayouts) if (l != VkPipelineLayout.Null) api.vkDestroyPipelineLayout(l);

        VkDescriptorSetLayout[] dLayouts = [_transLayout, _msLayout, _svLayout, _apLayout, _cubeLayout, _pmremDownLayout, _pmremFisLayout, _pmremIntegLayout, _shadDefLayout, _skyDomeLayout, _starLayout, _hazePostLayout, _fogPostLayout, _tonemapLayout, _lutViewerLayout];
        foreach (var d in dLayouts) if (d != VkDescriptorSetLayout.Null) api.vkDestroyDescriptorSetLayout(d);
    }
}
