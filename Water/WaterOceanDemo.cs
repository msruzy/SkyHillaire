using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.ShaderCompiler;
using Vortice.Vulkan;
using PmndrsSky.Demos;
using PmndrsSky.Sky;
using static Vortice.Vulkan.Vulkan;

namespace PmndrsSky.Water;

/// <summary>
/// Full Vulkan 1.3 + GLSL #version 450 migration of nathan-hekman/html-water-effect:
/// - 6-cascade 256x256 Tessendorf JONSWAP + Donelan-Banner + swell radix-2 IFFT ocean
/// - Mipmapped LEAN slope moments, Smith glitter, subsurface scatter, & world-space foam clipmaps
/// - CDLOD 17-level quadtree ocean surface mesh (160 km reach, 6.25 cm near-camera spacing)
/// - Hillaire atmosphere LUTs, round-robin reflection cubemap, & 2-layer analytical AA clouds
/// - Dual-filter Karis-average 8-level compute bloom + AgX tone mapping & IGN dithering
/// </summary>
public sealed unsafe class WaterOceanDemo : IDisposable
{
    public const int FftSize = 256;
    public const int Cascades = 6;
    public const int SimMipCount = 9; // log2(256) + 1
    public const int FoamTexSize = 512;
    public const int FoamTexMips = 10; // log2(512) + 1
    public const int FoamWorldRes = 1024;
    public const int FoamWorldMips = 11; // log2(1024) + 1
    public const int SkyLutWidth = 256;
    public const int SkyLutHeight = 144;
    public const int EnvSize = 256;
    public const int EnvMips = 9; // log2(256) + 1

    public const int GridQuads = 32;
    public const float LeafSize = 2.0f;
    public const float Lod0Range = 8.0f * LeafSize;
    public const int LodCount = 17;
    public const float MaxDist = 160_000.0f;
    public const int MaxNodes = 8192;
    public const int MaxBloomLevels = 8;

    private const float LoopPeriodS = 600.0f;
    private const float Deg2Rad = MathF.PI / 180.0f;
    private static readonly float[] CascL = [1103.0f, 211.3f, 39.7f, 7.43f, 1.393f, 0.2617f];
    private static readonly float[] FoamLevelSizes = [128.0f, 1024.0f];

    private readonly GraphicsDevice _device;
    private readonly ShaderCompilerHelper _compiler;
    public WaterConfig Config { get; } = new();

    private readonly VkSampleCountFlags _msaaSamples;
    private readonly VkSampler _sampRepeatAniso;

    // Simulation buffers & textures
    private readonly VulkanBuffer _simUbo;
    private readonly VulkanBuffer _h0Buf;
    private readonly VulkanBuffer _specA;
    private readonly VulkanBuffer _specB;
    private readonly VulkanBuffer _tmpA;
    private readonly VulkanBuffer _tmpB;

    private readonly VulkanImage _dispTex;
    private readonly VulkanImage _derivTex;
    private readonly VulkanImage _momTex;
    private readonly VkImageView[] _dispMipViews = new VkImageView[SimMipCount];
    private readonly VkImageView[] _derivMipViews = new VkImageView[SimMipCount];
    private readonly VkImageView[] _momMipViews = new VkImageView[SimMipCount];

    private readonly VulkanImage _foamTex;
    private readonly VulkanImage[] _foamWorld = new VulkanImage[2];
    private readonly VkImageView[][] _foamWorldMipViews = [new VkImageView[FoamWorldMips], new VkImageView[FoamWorldMips]];
    private readonly VulkanBuffer _foamUbo;
    private readonly int[] _foamPrevSnap = new int[4];
    private bool _foamFirst = true;
    private int _foamCur;

    // Atmosphere & EnvCube
    private readonly VulkanBuffer _atmoUbo;
    private readonly VulkanBuffer _frameUbo;
    private readonly VulkanBuffer _sunVisBuf;
    private readonly VulkanImage _transLut;
    private readonly VulkanImage _msLut;
    private readonly VulkanImage _skyLut;
    private readonly VulkanImage _envTex;
    private readonly VkImageView[] _envMipArrayViews = new VkImageView[EnvMips];

    // Height probe
    private readonly VulkanBuffer _probeOutBuf;
    private readonly VulkanBuffer[] _probeReadBuffers;
    private readonly bool[] _probeWritten;

    // CDLOD mesh & per-frame instance buffers
    private readonly VulkanBuffer _gridIndexBuf;
    private readonly VulkanBuffer[] _instBuffers;
    private readonly Vector4[] _instCpu = new Vector4[MaxNodes];
    private readonly double[] _ranges = new double[LodCount];
    private readonly double[] _planes = new double[16];
    private int _nodeCount;
    private double _ccx, _ccy, _ccz;
    private Matrix4x4 _viewProj;

    // Screen-sized HDR, depth, & bloom mip pyramids
    private uint _screenW;
    private uint _screenH;
    private int _bloomLevels = MaxBloomLevels;
    private VulkanImage? _colorMs;
    private VulkanImage? _depthMs;
    private VulkanImage _hdrResolve = null!;
    private VulkanImage _bloomTex = null!;
    private VulkanImage _bloomUpTex = null!;
    private VkImageView[] _bloomMipViews = [];
    private VkImageView[] _bloomUpMipViews = [];
    private VkDescriptorSet[] _bloomDownSets = [];
    private VkDescriptorSet[] _bloomUpSets = [];
    private VkDescriptorSet _compositeSet;

    // Compute pipelines & sets
    private VkDescriptorSetLayout _initLayout, _evolveLayout, _rowsLayout, _colsLayout, _simMipsLayout;
    private VkPipelineLayout _initPipeLayout, _evolvePipeLayout, _rowsPipeLayout, _colsPipeLayout, _simMipsPipeLayout;
    private VkPipeline _initPipe, _evolvePipe, _rowsPipe, _colsPipe, _simMipsPipe;
    private VkDescriptorSet _initSet, _evolveSet, _rowsSet, _colsSet;
    private readonly VkDescriptorSet[] _simMipsSets = new VkDescriptorSet[SimMipCount - 1];

    private VkDescriptorSetLayout _foamUpdLayout, _arr16MipsLayout;
    private VkPipelineLayout _foamUpdPipeLayout, _arr16MipsPipeLayout;
    private VkPipeline _foamUpdPipe, _arr16MipsPipe;
    private readonly VkDescriptorSet[] _foamUpdSets = new VkDescriptorSet[2];
    private readonly VkDescriptorSet[][] _foamMipsSets = [new VkDescriptorSet[FoamWorldMips - 1], new VkDescriptorSet[FoamWorldMips - 1]];

    private VkDescriptorSetLayout _transLayout, _msLayout, _skyViewLayout, _envLayout, _cubeMipsLayout, _sunVisLayout, _probeLayout;
    private VkPipelineLayout _transPipeLayout, _msPipeLayout, _skyViewPipeLayout, _envPipeLayout, _cubeMipsPipeLayout, _sunVisPipeLayout, _probePipeLayout;
    private VkPipeline _transPipe, _msPipe, _skyViewPipe, _envPipe, _cubeMipsPipe, _sunVisPipe, _probePipe;
    private VkDescriptorSet _transSet, _msSet, _skyViewSet, _envSet, _sunVisSet, _probeSet;
    private readonly VkDescriptorSet[] _cubeMipsSets = new VkDescriptorSet[EnvMips - 1];

    private VkDescriptorSetLayout _bloomDownLayout, _bloomUpLayout;
    private VkPipelineLayout _bloomDownPipeLayout, _bloomUpPipeLayout;
    private VkPipeline _bloomDownPipe, _bloomUpPipe;

    // Graphics pipelines & sets
    private VkDescriptorSetLayout _oceanLayout, _skyBgLayout, _compositeLayout;
    private VkPipelineLayout _oceanPipeLayout, _skyBgPipeLayout, _compositePipeLayout;
    private VkPipeline _oceanPipe, _skyBgPipe, _compositePipe;
    private readonly VkDescriptorSet[] _oceanSets = new VkDescriptorSet[2];
    private VkDescriptorSet _skyBgSet;

    // State
    private float _simTime;
    private uint _frameIndex;
    private float _lastSkyAltitude = float.NegativeInfinity;

    public WaterOceanDemo(GraphicsDevice device, ShaderCompilerHelper compiler, uint width, uint height)
    {
        _device = device;
        _compiler = compiler;
        _msaaSamples = device.Supports4xMsaa ? VkSampleCountFlags.Count4 : VkSampleCountFlags.Count1;
        _sampRepeatAniso = device.CreateSampler(VkFilter.Linear, VkSamplerAddressMode.Repeat, 16.0f, false, true, 16.0f);

        for (int l = 0; l < LodCount; l++)
            _ranges[l] = Lod0Range * Math.Pow(2.0, l);

        uint specBytes = FftSize * FftSize * Cascades * 16;
        _simUbo = new VulkanBuffer(device, (uint)sizeof(WaterSimUbo), VkBufferUsageFlags.UniformBuffer, true);
        _h0Buf = new VulkanBuffer(device, specBytes, VkBufferUsageFlags.StorageBuffer, false);
        _specA = new VulkanBuffer(device, specBytes, VkBufferUsageFlags.StorageBuffer, false);
        _specB = new VulkanBuffer(device, specBytes, VkBufferUsageFlags.StorageBuffer, false);
        _tmpA = new VulkanBuffer(device, specBytes, VkBufferUsageFlags.StorageBuffer, false);
        _tmpB = new VulkanBuffer(device, specBytes, VkBufferUsageFlags.StorageBuffer, false);

        _dispTex = CreateSimArrayTexture();
        _derivTex = CreateSimArrayTexture();
        _momTex = CreateSimArrayTexture();
        for (int m = 0; m < SimMipCount; m++)
        {
            _dispMipViews[m] = _dispTex.CreateSubView(VkImageViewType.Image2DArray, (uint)m, 1, 0, Cascades);
            _derivMipViews[m] = _derivTex.CreateSubView(VkImageViewType.Image2DArray, (uint)m, 1, 0, Cascades);
            _momMipViews[m] = _momTex.CreateSubView(VkImageViewType.Image2DArray, (uint)m, 1, 0, Cascades);
        }

        _foamTex = new VulkanImage(
            device, FoamTexSize, FoamTexSize, 1,
            VkFormat.R8G8B8A8Unorm,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.Image2D,
            FoamTexMips, 1);

        _foamUbo = new VulkanBuffer(device, (uint)sizeof(WaterFoamUbo), VkBufferUsageFlags.UniformBuffer, true);
        for (int i = 0; i < 2; i++)
        {
            _foamWorld[i] = new VulkanImage(
                device, FoamWorldRes, FoamWorldRes, 1,
                VkFormat.R16G16B16A16Sfloat,
                VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
                VkImageType.Image2D, VkImageViewType.Image2DArray,
                FoamWorldMips, 2);
            for (int m = 0; m < FoamWorldMips; m++)
                _foamWorldMipViews[i][m] = _foamWorld[i].CreateSubView(VkImageViewType.Image2DArray, (uint)m, 1, 0, 2);
        }

        _atmoUbo = new VulkanBuffer(device, (uint)sizeof(WaterAtmoUbo), VkBufferUsageFlags.UniformBuffer, true);
        _frameUbo = new VulkanBuffer(device, (uint)sizeof(WaterFrameUbo), VkBufferUsageFlags.UniformBuffer, true);
        _sunVisBuf = new VulkanBuffer(device, 16, VkBufferUsageFlags.StorageBuffer, false);

        _transLut = new VulkanImage(device, 256, 64, 1, VkFormat.R16G16B16A16Sfloat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);
        _msLut = new VulkanImage(device, 32, 32, 1, VkFormat.R16G16B16A16Sfloat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);
        _skyLut = new VulkanImage(device, SkyLutWidth, SkyLutHeight, 1, VkFormat.R16G16B16A16Sfloat, VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage);

        _envTex = new VulkanImage(
            device, EnvSize, EnvSize, 1,
            VkFormat.R16G16B16A16Sfloat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.ImageCube,
            EnvMips, 6, VkImageCreateFlags.CubeCompatible);
        for (int m = 0; m < EnvMips; m++)
            _envMipArrayViews[m] = _envTex.CreateSubView(VkImageViewType.Image2DArray, (uint)m, 1, 0, 6);

        _probeOutBuf = new VulkanBuffer(device, 16, VkBufferUsageFlags.StorageBuffer | VkBufferUsageFlags.TransferSrc, false);
        int swapCount = Math.Max(1, device.Swapchain.ImageCount);
        _probeReadBuffers = new VulkanBuffer[swapCount];
        _probeWritten = new bool[swapCount];
        _instBuffers = new VulkanBuffer[swapCount];
        uint instBytes = (uint)(MaxNodes * sizeof(Vector4));
        for (int i = 0; i < swapCount; i++)
        {
            _probeReadBuffers[i] = new VulkanBuffer(device, 16, VkBufferUsageFlags.TransferDst, true, hostRandom: true);
            _instBuffers[i] = new VulkanBuffer(device, instBytes, VkBufferUsageFlags.VertexBuffer, true);
        }

        // Indexed 32x32 CDLOD patch grid
        ushort[] idx = new ushort[GridQuads * GridQuads * 6];
        int k = 0;
        for (int j = 0; j < GridQuads; j++)
        {
            for (int i = 0; i < GridQuads; i++)
            {
                ushort a = (ushort)(i + j * (GridQuads + 1));
                ushort b = (ushort)(a + 1);
                ushort c = (ushort)(a + GridQuads + 1);
                ushort d = (ushort)(c + 1);
                idx[k++] = a; idx[k++] = c; idx[k++] = d;
                idx[k++] = a; idx[k++] = d; idx[k++] = b;
            }
        }
        _gridIndexBuf = VulkanBuffer.CreateDeviceLocal<ushort>(device, idx, VkBufferUsageFlags.IndexBuffer);

        CreateComputePipelines();
        CreateGraphicsPipelines();
        TransitionStaticImages();
        GenerateFoamDetailTexture();
        ResizeScreenTargets(width, height);
    }

    private VulkanImage CreateSimArrayTexture()
    {
        return new VulkanImage(
            _device, FftSize, FftSize, 1,
            VkFormat.R16G16B16A16Sfloat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.Image2DArray,
            SimMipCount, Cascades);
    }

    public void ResetSimulationState()
    {
        _foamFirst = true;
        _foamCur = 0;
        _lastSkyAltitude = float.NegativeInfinity;
        Config.DirtySpectrum = true;
        Config.DirtyLut = true;
        Config.EnvFullRefreshFrames = 2;
        Config.WaterHeightUnderCamera = 0.0f;
    }

    private void CreateComputePipelines()
    {
        // 1. SIM_INIT
        _initLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute));
        _initPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _initLayout);
        _initPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/ocean_init.comp", _initPipeLayout);
        _initSet = VulkanPipelineUtils.AllocateSet(_device, _initLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _initSet, 0, _simUbo);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _initSet, 1, _h0Buf);

        // 2. SIM_EVOLVE
        _evolveLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute));
        _evolvePipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _evolveLayout);
        _evolvePipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/ocean_evolve.comp", _evolvePipeLayout);
        _evolveSet = VulkanPipelineUtils.AllocateSet(_device, _evolveLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _evolveSet, 0, _simUbo);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _evolveSet, 1, _h0Buf);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _evolveSet, 2, _specA);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _evolveSet, 3, _specB);

        // 3. FFT_ROWS
        _rowsLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute));
        _rowsPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _rowsLayout);
        _rowsPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/ocean_fft_rows.comp", _rowsPipeLayout);
        _rowsSet = VulkanPipelineUtils.AllocateSet(_device, _rowsLayout);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _rowsSet, 0, _specA);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _rowsSet, 1, _specB);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _rowsSet, 2, _tmpA);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _rowsSet, 3, _tmpB);

        // 4. FFT_COLS
        _colsLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _colsPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _colsLayout);
        _colsPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/ocean_fft_cols.comp", _colsPipeLayout);
        _colsSet = VulkanPipelineUtils.AllocateSet(_device, _colsLayout);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _colsSet, 0, _tmpA);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _colsSet, 1, _tmpB);
        VulkanPipelineUtils.WriteStorageImage(_device, _colsSet, 2, _dispMipViews[0]);
        VulkanPipelineUtils.WriteStorageImage(_device, _colsSet, 3, _derivMipViews[0]);
        VulkanPipelineUtils.WriteStorageImage(_device, _colsSet, 4, _momMipViews[0]);

        // 5. SIM_MIPS
        _simMipsLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _simMipsPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _simMipsLayout);
        _simMipsPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/ocean_sim_mips.comp", _simMipsPipeLayout);
        for (int m = 1; m < SimMipCount; m++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _simMipsLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 0, _dispMipViews[m - 1], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 1, _derivMipViews[m - 1], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 2, _momMipViews[m - 1], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 3, _dispMipViews[m]);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 4, _derivMipViews[m]);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 5, _momMipViews[m]);
            _simMipsSets[m - 1] = set;
        }

        // 6. FOAM_UPDATE + ARRAY16_MIPS
        _foamUpdLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute));
        _foamUpdPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _foamUpdLayout);
        _foamUpdPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/foam_update.comp", _foamUpdPipeLayout);
        for (int i = 0; i < 2; i++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _foamUpdLayout);
            VulkanPipelineUtils.WriteUniformBuffer(_device, set, 0, _foamUbo);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 1, _foamWorldMipViews[1 - i][0], _device.LinearRepeatSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 2, _foamWorldMipViews[i][0]);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 3, _dispTex.View, _device.LinearRepeatSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 4, _derivTex.View, _device.LinearRepeatSampler);
            _foamUpdSets[i] = set;
        }

        _arr16MipsLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _arr16MipsPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _arr16MipsLayout);
        _arr16MipsPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/array16_mips.comp", _arr16MipsPipeLayout);
        for (int i = 0; i < 2; i++)
        {
            for (int m = 1; m < FoamWorldMips; m++)
            {
                VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _arr16MipsLayout);
                VulkanPipelineUtils.WriteCombinedImage(_device, set, 0, _foamWorldMipViews[i][m - 1], _device.NearestClampSampler);
                VulkanPipelineUtils.WriteStorageImage(_device, set, 1, _foamWorldMipViews[i][m]);
                _foamMipsSets[i][m - 1] = set;
            }
        }

        // 7. Atmosphere LUTs + EnvCube + CubeMips + SunVis
        _transLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _transPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _transLayout);
        _transPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/water_transmittance.comp", _transPipeLayout);
        _transSet = VulkanPipelineUtils.AllocateSet(_device, _transLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _transSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteStorageImage(_device, _transSet, 1, _transLut.View);

        _msLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _msPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _msLayout);
        _msPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/water_multiscatter.comp", _msPipeLayout);
        _msSet = VulkanPipelineUtils.AllocateSet(_device, _msLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _msSet, 0, _atmoUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _msSet, 1, _transLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _msSet, 2, _msLut.View);

        _skyViewLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _skyViewPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _skyViewLayout);
        _skyViewPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/water_skyview.comp", _skyViewPipeLayout);
        _skyViewSet = VulkanPipelineUtils.AllocateSet(_device, _skyViewLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _skyViewSet, 0, _frameUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyViewSet, 1, _transLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyViewSet, 2, _msLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _skyViewSet, 3, _skyLut.View);

        _envLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _envPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _envLayout);
        _envPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/water_env_cube.comp", _envPipeLayout);
        _envSet = VulkanPipelineUtils.AllocateSet(_device, _envLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _envSet, 0, _frameUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _envSet, 1, _transLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _envSet, 2, _skyLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageImage(_device, _envSet, 3, _envMipArrayViews[0]);

        _cubeMipsLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _cubeMipsPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _cubeMipsLayout);
        _cubeMipsPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/cube_mips.comp", _cubeMipsPipeLayout);
        for (int m = 1; m < EnvMips; m++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _cubeMipsLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 0, _envMipArrayViews[m - 1], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 1, _envMipArrayViews[m]);
            _cubeMipsSets[m - 1] = set;
        }

        _sunVisLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute));
        _sunVisPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _sunVisLayout);
        _sunVisPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/water_sun_vis.comp", _sunVisPipeLayout);
        _sunVisSet = VulkanPipelineUtils.AllocateSet(_device, _sunVisLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _sunVisSet, 0, _frameUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _sunVisSet, 1, _transLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _sunVisSet, 2, _skyLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _sunVisSet, 3, _sunVisBuf);

        // 8. HEIGHT_PROBE
        _probeLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Compute));
        _probePipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _probeLayout);
        _probePipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/height_probe.comp", _probePipeLayout);
        _probeSet = VulkanPipelineUtils.AllocateSet(_device, _probeLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _probeSet, 0, _frameUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _probeSet, 1, _dispTex.View, _device.LinearRepeatSampler);
        VulkanPipelineUtils.WriteStorageBuffer(_device, _probeSet, 2, _probeOutBuf);

        // 9. BLOOM_DOWN & BLOOM_UP
        _bloomDownLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _bloomDownPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(
            _device, _bloomDownLayout, (uint)sizeof(WaterBloomPush), VkShaderStageFlags.Compute);
        _bloomDownPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/bloom_down.comp", _bloomDownPipeLayout);

        _bloomUpLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        _bloomUpPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(
            _device, _bloomUpLayout, (uint)sizeof(WaterBloomPush), VkShaderStageFlags.Compute);
        _bloomUpPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/bloom_up.comp", _bloomUpPipeLayout);
    }

    private void CreateGraphicsPipelines()
    {
        VkUtf8ReadOnlyString entry = "main"u8;
        VkPipelineInputAssemblyStateCreateInfo inputAssembly = new(VkPrimitiveTopology.TriangleList);
        VkPipelineViewportStateCreateInfo viewportState = new(1, 1);
        VkDynamicState* dynStates = stackalloc VkDynamicState[2] { VkDynamicState.Viewport, VkDynamicState.Scissor };
        VkPipelineDynamicStateCreateInfo dynamicState = new()
        {
            dynamicStateCount = 2,
            pDynamicStates = dynStates
        };
        VkPipelineMultisampleStateCreateInfo msaaState = _msaaSamples == VkSampleCountFlags.Count4
            ? new VkPipelineMultisampleStateCreateInfo { rasterizationSamples = VkSampleCountFlags.Count4, minSampleShading = 1.0f }
            : VkPipelineMultisampleStateCreateInfo.Default;

        VkPipelineColorBlendAttachmentState opaqueAtt = new()
        {
            blendEnable = false,
            colorWriteMask = VkColorComponentFlags.All
        };
        VkPipelineColorBlendStateCreateInfo opaqueBlend = new(1, &opaqueAtt);

        VkFormat hdrFmt = SkySystem.HdrFormat;
        VkPipelineRenderingCreateInfo hdrRenderInfo = new()
        {
            colorAttachmentCount = 1,
            pColorAttachmentFormats = &hdrFmt,
            depthAttachmentFormat = SkySystem.DepthFormat
        };

        // 1. Ocean Surface Pipeline (instanced CDLOD quadtree, reverse-Z depth Compare=Greater)
        _oceanLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(4, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(5, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(6, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(7, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(8, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(9, VkDescriptorType.StorageBuffer, 1, VkShaderStageFlags.Fragment));
        _oceanPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _oceanLayout);

        for (int i = 0; i < 2; i++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _oceanLayout);
            VulkanPipelineUtils.WriteUniformBuffer(_device, set, 0, _frameUbo);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 1, _transLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 2, _skyLut.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 3, _dispTex.View, _sampRepeatAniso);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 4, _derivTex.View, _sampRepeatAniso);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 5, _momTex.View, _sampRepeatAniso);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 6, _foamTex.View, _sampRepeatAniso);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 7, _envTex.View, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 8, _foamWorld[i].View, _sampRepeatAniso);
            VulkanPipelineUtils.WriteStorageBuffer(_device, set, 9, _sunVisBuf);
            _oceanSets[i] = set;
        }

        VkShaderModule oVert = _compiler.CreateShaderModule(_device, "water/ocean_surface.vert", ShaderKind.VertexShader);
        VkShaderModule oFrag = _compiler.CreateShaderModule(_device, "water/ocean_surface.frag", ShaderKind.FragmentShader);
        VkPipelineShaderStageCreateInfo* oStages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = oVert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = oFrag, pName = entry }
        };
        VkVertexInputBindingDescription instBinding = new((uint)sizeof(Vector4), VkVertexInputRate.Instance);
        VkVertexInputAttributeDescription instAttr = new(0, VkFormat.R32G32B32A32Sfloat, 0);
        VkPipelineVertexInputStateCreateInfo oceanVertexInput = new()
        {
            vertexBindingDescriptionCount = 1,
            pVertexBindingDescriptions = &instBinding,
            vertexAttributeDescriptionCount = 1,
            pVertexAttributeDescriptions = &instAttr
        };
        VkPipelineRasterizationStateCreateInfo oceanRaster = VkPipelineRasterizationStateCreateInfo.CullNone;
        VkPipelineDepthStencilStateCreateInfo oceanDepth = new()
        {
            depthTestEnable = true,
            depthWriteEnable = true,
            depthCompareOp = VkCompareOp.Greater
        };
        VkGraphicsPipelineCreateInfo oceanPipeInfo = new()
        {
            pNext = &hdrRenderInfo,
            stageCount = 2,
            pStages = oStages,
            pVertexInputState = &oceanVertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &oceanRaster,
            pMultisampleState = &msaaState,
            pDepthStencilState = &oceanDepth,
            pColorBlendState = &opaqueBlend,
            pDynamicState = &dynamicState,
            layout = _oceanPipeLayout
        };
        _device.DeviceApi.vkCreateGraphicsPipeline(oceanPipeInfo, out _oceanPipe).CheckResult();
        _device.DeviceApi.vkDestroyShaderModule(oVert);
        _device.DeviceApi.vkDestroyShaderModule(oFrag);

        // 2. Background Sky + Clouds Pipeline (reverse-Z Equal @ 0.0, MSAA matching)
        _skyBgLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _skyBgPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, _skyBgLayout);
        _skyBgSet = VulkanPipelineUtils.AllocateSet(_device, _skyBgLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _skyBgSet, 0, _frameUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyBgSet, 1, _transLut.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _skyBgSet, 2, _skyLut.View, _device.LinearClampSampler);

        VkShaderModule sVert = _compiler.CreateShaderModule(_device, "water/water_sky.vert", ShaderKind.VertexShader);
        VkShaderModule sFrag = _compiler.CreateShaderModule(_device, "water/water_sky.frag", ShaderKind.FragmentShader);
        VkPipelineShaderStageCreateInfo* sStages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = sVert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = sFrag, pName = entry }
        };
        VkPipelineVertexInputStateCreateInfo emptyVertexInput = new();
        VkPipelineDepthStencilStateCreateInfo skyDepth = new()
        {
            depthTestEnable = true,
            depthWriteEnable = false,
            depthCompareOp = VkCompareOp.Equal
        };
        VkGraphicsPipelineCreateInfo skyPipeInfo = new()
        {
            pNext = &hdrRenderInfo,
            stageCount = 2,
            pStages = sStages,
            pVertexInputState = &emptyVertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &oceanRaster,
            pMultisampleState = &msaaState,
            pDepthStencilState = &skyDepth,
            pColorBlendState = &opaqueBlend,
            pDynamicState = &dynamicState,
            layout = _skyBgPipeLayout
        };
        _device.DeviceApi.vkCreateGraphicsPipeline(skyPipeInfo, out _skyBgPipe).CheckResult();
        _device.DeviceApi.vkDestroyShaderModule(sVert);
        _device.DeviceApi.vkDestroyShaderModule(sFrag);

        // 3. AgX Composite Pipeline -> Swapchain
        _compositeLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _compositePipeLayout = VulkanPipelineUtils.CreatePipelineLayout(
            _device, _compositeLayout, (uint)sizeof(WaterCompositePush), VkShaderStageFlags.Fragment);
        _compositePipe = VulkanPipelineUtils.CreateFullscreenGraphicsPipeline(
            _device, _compiler,
            "post/fullscreen.vert", "water/water_composite.frag",
            _compositePipeLayout, _device.Swapchain.Format);
        _compositeSet = VulkanPipelineUtils.AllocateSet(_device, _compositeLayout);
    }

    private void TransitionStaticImages()
    {
        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        TransitionToRead(cmd, _dispTex, 0, SimMipCount, 0, Cascades);
        TransitionToRead(cmd, _derivTex, 0, SimMipCount, 0, Cascades);
        TransitionToRead(cmd, _momTex, 0, SimMipCount, 0, Cascades);
        TransitionToRead(cmd, _foamTex, 0, FoamTexMips, 0, 1);
        TransitionToRead(cmd, _foamWorld[0], 0, FoamWorldMips, 0, 2);
        TransitionToRead(cmd, _foamWorld[1], 0, FoamWorldMips, 0, 2);
        TransitionToRead(cmd, _transLut, 0, 1, 0, 1);
        TransitionToRead(cmd, _msLut, 0, 1, 0, 1);
        TransitionToRead(cmd, _skyLut, 0, 1, 0, 1);
        TransitionToRead(cmd, _envTex, 0, EnvMips, 0, 6);
        _device.EndSingleTimeCommands(cmd);
    }

    private void TransitionToRead(VkCommandBuffer cmd, VulkanImage img, uint baseMip, uint mipCount, uint baseLayer, uint layerCount)
    {
        _device.TransitionImageLayout(
            cmd, img.Handle,
            VkImageLayout.Undefined, VkImageLayout.ShaderReadOnlyOptimal,
            0, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.AllCommands,
            img.AspectMask, baseMip, mipCount, baseLayer, layerCount);
    }

    private void GenerateFoamDetailTexture()
    {
        VkDescriptorSetLayout genLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        VkPipelineLayout genPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, genLayout);
        VkPipeline genPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/foam_tex_gen.comp", genPipeLayout);
        VkDescriptorSet genSet = VulkanPipelineUtils.AllocateSet(_device, genLayout);

        VkDescriptorSetLayout mipLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Compute),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.StorageImage, 1, VkShaderStageFlags.Compute));
        VkPipelineLayout mipPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(_device, mipLayout);
        VkPipeline mipPipe = VulkanPipelineUtils.CreateComputePipeline(_device, _compiler, "water/rgba8_mips.comp", mipPipeLayout);

        VkImageView[] mips = new VkImageView[FoamTexMips];
        VkDescriptorSet[] mipSets = new VkDescriptorSet[FoamTexMips - 1];
        for (int m = 0; m < FoamTexMips; m++)
            mips[m] = _foamTex.CreateSubView(VkImageViewType.Image2D, (uint)m, 1, 0, 1);

        VulkanPipelineUtils.WriteStorageImage(_device, genSet, 0, mips[0]);
        for (int m = 1; m < FoamTexMips; m++)
        {
            mipSets[m - 1] = VulkanPipelineUtils.AllocateSet(_device, mipLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, mipSets[m - 1], 0, mips[m - 1], _device.NearestClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, mipSets[m - 1], 1, mips[m]);
        }

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        _device.TransitionImageLayout(
            cmd, _foamTex.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 1);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, genPipe);
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, genPipeLayout, 0, 1, &genSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, FoamTexSize / 8, FoamTexSize / 8, 1);

        _device.TransitionImageLayout(
            cmd, _foamTex.Handle,
            VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 1);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, mipPipe);
        for (int m = 1; m < FoamTexMips; m++)
        {
            uint s = (uint)(FoamTexSize >> m);
            _device.TransitionImageLayout(
                cmd, _foamTex.Handle,
                VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 1);

            VkDescriptorSet ms = mipSets[m - 1];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, mipPipeLayout, 0, 1, &ms, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (s + 7) / 8, (s + 7) / 8, 1);

            _device.TransitionImageLayout(
                cmd, _foamTex.Handle,
                VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 1);
        }

        _device.EndSingleTimeCommands(cmd);

        var api = _device.DeviceApi;
        api.vkFreeDescriptorSets(_device.DescriptorPool, 1, &genSet);
        fixed (VkDescriptorSet* pMipSets = mipSets)
            api.vkFreeDescriptorSets(_device.DescriptorPool, (uint)mipSets.Length, pMipSets);

        api.vkDestroyPipeline(genPipe);
        api.vkDestroyPipelineLayout(genPipeLayout);
        api.vkDestroyDescriptorSetLayout(genLayout);

        api.vkDestroyPipeline(mipPipe);
        api.vkDestroyPipelineLayout(mipPipeLayout);
        api.vkDestroyDescriptorSetLayout(mipLayout);
    }

    public void ResizeScreenTargets(uint width, uint height)
    {
        if (width == 0 || height == 0 || (width == _screenW && height == _screenH))
            return;

        _screenW = width;
        _screenH = height;

        DisposeScreenTargets();

        if (_msaaSamples == VkSampleCountFlags.Count4)
        {
            _colorMs = new VulkanImage(
                _device, width, height, 1, SkySystem.HdrFormat,
                VkImageUsageFlags.ColorAttachment,
                VkImageType.Image2D, VkImageViewType.Image2D,
                1, 1, VkImageCreateFlags.None, VkImageAspectFlags.Color,
                VkSampleCountFlags.Count4);
        }

        _depthMs = new VulkanImage(
            _device, width, height, 1, SkySystem.DepthFormat,
            VkImageUsageFlags.DepthStencilAttachment,
            VkImageType.Image2D, VkImageViewType.Image2D,
            1, 1, VkImageCreateFlags.None, VkImageAspectFlags.Depth,
            _msaaSamples);

        _hdrResolve = new VulkanImage(
            _device, width, height, 1, SkySystem.HdrFormat,
            VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.Sampled);

        uint bw = Math.Max(1u, width >> 1);
        uint bh = Math.Max(1u, height >> 1);
        int maxLog = (int)MathF.Floor(MathF.Log2(Math.Max(bw, bh))) + 1;
        _bloomLevels = Math.Clamp(maxLog, 1, MaxBloomLevels);

        _bloomTex = new VulkanImage(
            _device, bw, bh, 1, SkySystem.HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.Image2D,
            (uint)_bloomLevels, 1);

        _bloomUpTex = new VulkanImage(
            _device, bw, bh, 1, SkySystem.HdrFormat,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.Storage,
            VkImageType.Image2D, VkImageViewType.Image2D,
            (uint)_bloomLevels, 1);

        _bloomMipViews = new VkImageView[_bloomLevels];
        _bloomUpMipViews = new VkImageView[_bloomLevels];
        for (int m = 0; m < _bloomLevels; m++)
        {
            _bloomMipViews[m] = _bloomTex.CreateSubView(VkImageViewType.Image2D, (uint)m, 1, 0, 1);
            _bloomUpMipViews[m] = _bloomUpTex.CreateSubView(VkImageViewType.Image2D, (uint)m, 1, 0, 1);
        }

        _bloomDownSets = new VkDescriptorSet[_bloomLevels];
        for (int m = 0; m < _bloomLevels; m++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _bloomDownLayout);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 0, m == 0 ? _hdrResolve.View : _bloomMipViews[m - 1], _device.LinearClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 1, _bloomMipViews[m]);
            _bloomDownSets[m] = set;
        }

        int upCount = Math.Max(0, _bloomLevels - 1);
        _bloomUpSets = new VkDescriptorSet[upCount];
        for (int m = _bloomLevels - 1, idx = 0; m > 0; m--, idx++)
        {
            VkDescriptorSet set = VulkanPipelineUtils.AllocateSet(_device, _bloomUpLayout);
            VkImageView srcView = m < _bloomLevels - 1 ? _bloomUpMipViews[m] : _bloomMipViews[m];
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 0, srcView, _device.LinearClampSampler);
            VulkanPipelineUtils.WriteCombinedImage(_device, set, 1, _bloomMipViews[m - 1], _device.LinearClampSampler);
            VulkanPipelineUtils.WriteStorageImage(_device, set, 2, _bloomUpMipViews[m - 1]);
            _bloomUpSets[idx] = set;
        }

        VkImageView finalBloomView = _bloomLevels > 1 ? _bloomUpMipViews[0] : _bloomMipViews[0];
        VulkanPipelineUtils.WriteCombinedImage(_device, _compositeSet, 0, _hdrResolve.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _compositeSet, 1, finalBloomView, _device.LinearClampSampler);

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        if (_colorMs != null)
        {
            _device.TransitionImageLayout(
                cmd, _colorMs.Handle,
                VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal,
                0, VkAccessFlags2.ColorAttachmentWrite,
                VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.ColorAttachmentOutput);
        }
        _device.TransitionImageLayout(
            cmd, _depthMs.Handle,
            VkImageLayout.Undefined, VkImageLayout.DepthStencilAttachmentOptimal,
            0, VkAccessFlags2.DepthStencilAttachmentWrite,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.EarlyFragmentTests,
            VkImageAspectFlags.Depth);
        TransitionToRead(cmd, _hdrResolve, 0, 1, 0, 1);
        TransitionToRead(cmd, _bloomTex, 0, (uint)_bloomLevels, 0, 1);
        TransitionToRead(cmd, _bloomUpTex, 0, (uint)_bloomLevels, 0, 1);
        _device.EndSingleTimeCommands(cmd);
    }

    public void UpdateAndRender(
        VkCommandBuffer cmd,
        VkImageView swapView,
        VkExtent2D extent,
        uint frameIdx,
        float dt,
        OrbitFlyCamera camera)
    {
        if (extent.width == 0 || extent.height == 0)
            return;

        ResizeScreenTargets(extent.width, extent.height);

        // Read back previous completed height probe from this swapchain frame slot (already fenced)
        if (_probeWritten[frameIdx])
        {
            Config.WaterHeightUnderCamera = _probeReadBuffers[frameIdx].Read<float>();
        }

        if (Config.KeepAboveWaves && camera.Mode == CameraControlMode.FreeFly)
        {
            camera.SmoothClampAboveSurface(Config.WaterHeightUnderCamera + 0.9f, dt, 3000.0f);
        }

        float clampedDt = Math.Clamp(dt, 0.0001f, 0.1f);
        _simTime += clampedDt;
        if (_simTime > LoopPeriodS)
            _simTime -= LoopPeriodS;
        _frameIndex++;

        Vector3 camPos = camera.Position;
        float aspect = (float)extent.width / extent.height;
        float fovYRad = camera.FovDeg * Deg2Rad;

        WriteFrameUniforms(camPos, camera.Forward, fovYRad, aspect, extent.width, extent.height, _simTime);
        WriteSimUniforms(_simTime, clampedDt);
        WriteFoamUniforms(camPos, clampedDt);
        SelectCdlodNodes(camPos);

        if (_nodeCount > 0)
        {
            _instBuffers[frameIdx].WriteSpan(_instCpu.AsSpan(0, _nodeCount));
        }

        // ---- Compute Passes ----
        if (Config.DirtySpectrum)
        {
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _initPipe);
            VkDescriptorSet initSet = _initSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _initPipeLayout, 0, 1, &initSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, FftSize / 16, FftSize / 16, Cascades);
            _device.MemoryBarrier(cmd, VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader);
            Config.DirtySpectrum = false;
        }

        if (Config.DirtyLut)
        {
            _atmoUbo.Write(new WaterAtmoUbo { Haze = new Vector4(Config.Haze, 0.0f, 0.0f, 0.0f) });

            _device.TransitionImageLayout(cmd, _transLut.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader);
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _transPipe);
            VkDescriptorSet tSet = _transSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _transPipeLayout, 0, 1, &tSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, 256 / 8, 64 / 8, 1);
            _device.TransitionImageLayout(cmd, _transLut.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader);

            _device.TransitionImageLayout(cmd, _msLut.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader);
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _msPipe);
            VkDescriptorSet mSet = _msSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _msPipeLayout, 0, 1, &mSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, 32 / 8, 32 / 8, 1);
            _device.TransitionImageLayout(cmd, _msLut.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader);

            Config.DirtyLut = false;
        }

        EncodeOceanSimAndFoam(cmd);

        // Camera wave height probe + transfer copy to readback slot
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _probePipe);
        VkDescriptorSet pSet = _probeSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _probePipeLayout, 0, 1, &pSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, 1, 1, 1);

        _device.MemoryBarrier(cmd, VkAccessFlags2.ShaderWrite, VkAccessFlags2.TransferRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.Transfer);
        VkBufferCopy probeCopy = new() { srcOffset = 0, dstOffset = 0, size = 16 };
        _device.DeviceApi.vkCmdCopyBuffer(cmd, _probeOutBuf.Handle, _probeReadBuffers[frameIdx].Handle, 1, &probeCopy);
        _probeWritten[frameIdx] = true;

        // SkyView LUT (refreshed on LUT/sun changes or > 25 cm altitude move)
        if (Config.EnvFullRefreshFrames > 0 || MathF.Abs(camPos.Y - _lastSkyAltitude) > 0.25f)
        {
            _device.TransitionImageLayout(cmd, _skyLut.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader);
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _skyViewPipe);
            VkDescriptorSet svSet = _skyViewSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _skyViewPipeLayout, 0, 1, &svSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (SkyLutWidth + 7) / 8, (SkyLutHeight + 7) / 8, 1);
            _device.TransitionImageLayout(cmd, _skyLut.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands);
            _lastSkyAltitude = camPos.Y;
        }

        // Solar disc cloud transmittance
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _sunVisPipe);
        VkDescriptorSet sunSet = _sunVisSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _sunVisPipeLayout, 0, 1, &sunSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, 1, 1, 1);
        _device.MemoryBarrier(cmd, VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader);

        // Reflection EnvCube (round-robin 1 face per frame or all 6 after changes) + tent mips
        _device.TransitionImageLayout(cmd, _envTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
            VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 6);
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _envPipe);
        VkDescriptorSet eSet = _envSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _envPipeLayout, 0, 1, &eSet, 0, null);
        uint faces = Config.EnvFullRefreshFrames > 0 ? 6u : 1u;
        _device.DeviceApi.vkCmdDispatch(cmd, EnvSize / 8, EnvSize / 8, faces);
        if (Config.EnvFullRefreshFrames > 0)
            Config.EnvFullRefreshFrames--;

        _device.TransitionImageLayout(cmd, _envTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 6);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _cubeMipsPipe);
        for (int m = 1; m < EnvMips; m++)
        {
            uint s = (uint)Math.Max(1, EnvSize >> m);
            _device.TransitionImageLayout(cmd, _envTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 6);

            VkDescriptorSet cmSet = _cubeMipsSets[m - 1];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _cubeMipsPipeLayout, 0, 1, &cmSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (s + 7) / 8, (s + 7) / 8, 6);

            _device.TransitionImageLayout(cmd, _envTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 6);
        }

        // ---- HDR Main Render Pass (Ocean + Sky/Clouds, Reverse-Z, 4x MSAA) ----
        _device.TransitionImageLayout(
            cmd, _hdrResolve.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.ColorAttachmentOptimal,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ColorAttachmentWrite,
            VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ColorAttachmentOutput);

        bool useMsaa = _msaaSamples == VkSampleCountFlags.Count4 && _colorMs != null;
        VkRenderingAttachmentInfo hdrColorAtt = new()
        {
            imageView = useMsaa ? _colorMs!.View : _hdrResolve.View,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            resolveMode = useMsaa ? VkResolveModeFlags.Average : VkResolveModeFlags.None,
            resolveImageView = useMsaa ? _hdrResolve.View : VkImageView.Null,
            resolveImageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Clear,
            storeOp = VkAttachmentStoreOp.Store,
            clearValue = new VkClearValue(0, 0, 0, 1)
        };
        VkRenderingAttachmentInfo hdrDepthAtt = new()
        {
            imageView = _depthMs!.View,
            imageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Clear,
            storeOp = VkAttachmentStoreOp.Store,
            clearValue = new VkClearValue(0.0f, 0) // Reverse-Z far = 0.0
        };
        VkRenderingInfo mainRenderInfo = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &hdrColorAtt,
            pDepthAttachment = &hdrDepthAtt
        };

        _device.DeviceApi.vkCmdBeginRendering(cmd, &mainRenderInfo);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, new VkViewport(0, 0, extent.width, extent.height, 0, 1));
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, new VkRect2D(VkOffset2D.Zero, extent));

        if (_nodeCount > 0)
        {
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _oceanPipe);
            VkDescriptorSet oSet = _oceanSets[_foamCur];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _oceanPipeLayout, 0, 1, &oSet, 0, null);
            _device.DeviceApi.vkCmdBindVertexBuffer(cmd, 0, _instBuffers[frameIdx].Handle);
            _device.DeviceApi.vkCmdBindIndexBuffer(cmd, _gridIndexBuf.Handle, 0, VkIndexType.Uint16);
            _device.DeviceApi.vkCmdDrawIndexed(cmd, (uint)(GridQuads * GridQuads * 6), (uint)_nodeCount, 0, 0, 0);
        }

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _skyBgPipe);
        VkDescriptorSet sSet = _skyBgSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _skyBgPipeLayout, 0, 1, &sSet, 0, null);
        _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);

        _device.DeviceApi.vkCmdEndRendering(cmd);

        _device.TransitionImageLayout(
            cmd, _hdrResolve.Handle,
            VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ColorAttachmentWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.FragmentShader);

        // ---- Compute Bloom Downsample + Additive Upsample ----
        EncodeBloomCompute(cmd);

        // ---- Final AgX Composite -> Swapchain ----
        VkRenderingAttachmentInfo swapAtt = new()
        {
            imageView = swapView,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Clear,
            storeOp = VkAttachmentStoreOp.Store,
            clearValue = new VkClearValue(0, 0, 0, 1)
        };
        VkRenderingInfo swapRenderInfo = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &swapAtt
        };

        _device.DeviceApi.vkCmdBeginRendering(cmd, &swapRenderInfo);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, new VkViewport(0, 0, extent.width, extent.height, 0, 1));
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, new VkRect2D(VkOffset2D.Zero, extent));
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _compositePipe);
        VkDescriptorSet cSet = _compositeSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _compositePipeLayout, 0, 1, &cSet, 0, null);
        var compPush = new WaterCompositePush
        {
            P = new Vector4(Config.Exposure, Config.Bloom, _frameIndex % 64, 0.10f),
            Q = new Vector4(1.05f, 1.06f, -0.19f, 0.0f)
        };
        _device.DeviceApi.vkCmdPushConstants(cmd, _compositePipeLayout, VkShaderStageFlags.Fragment, 0, (uint)sizeof(WaterCompositePush), &compPush);
        _device.DeviceApi.vkCmdDraw(cmd, 3, 1, 0, 0);
        _device.DeviceApi.vkCmdEndRendering(cmd);
    }

    private void EncodeOceanSimAndFoam(VkCommandBuffer cmd)
    {
        // Evolve
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _evolvePipe);
        VkDescriptorSet evSet = _evolveSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _evolvePipeLayout, 0, 1, &evSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, FftSize / 16, FftSize / 16, Cascades);
        _device.MemoryBarrier(cmd, VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader);

        // FFT Rows
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _rowsPipe);
        VkDescriptorSet rSet = _rowsSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _rowsPipeLayout, 0, 1, &rSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, FftSize, 1, Cascades);
        _device.MemoryBarrier(cmd, VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader);

        // FFT Cols -> Mip 0 of dispTex, derivTex, momTex
        _device.TransitionImageLayout(cmd, _dispTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);
        _device.TransitionImageLayout(cmd, _derivTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);
        _device.TransitionImageLayout(cmd, _momTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _colsPipe);
        VkDescriptorSet cSet = _colsSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _colsPipeLayout, 0, 1, &cSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, FftSize, 1, Cascades);

        _device.TransitionImageLayout(cmd, _dispTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);
        _device.TransitionImageLayout(cmd, _derivTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);
        _device.TransitionImageLayout(cmd, _momTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, Cascades);

        // Cascade Mipmaps
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _simMipsPipe);
        for (int m = 1; m < SimMipCount; m++)
        {
            uint s = (uint)Math.Max(1, FftSize >> m);
            _device.TransitionImageLayout(cmd, _dispTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);
            _device.TransitionImageLayout(cmd, _derivTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);
            _device.TransitionImageLayout(cmd, _momTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);

            VkDescriptorSet smSet = _simMipsSets[m - 1];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _simMipsPipeLayout, 0, 1, &smSet, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (s + 7) / 8, (s + 7) / 8, Cascades);

            _device.TransitionImageLayout(cmd, _dispTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);
            _device.TransitionImageLayout(cmd, _derivTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);
            _device.TransitionImageLayout(cmd, _momTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.AllCommands,
                VkImageAspectFlags.Color, (uint)m, 1, 0, Cascades);
        }

        // World-space Ping-Pong Foam Clipmaps
        _foamCur = 1 - _foamCur;
        VulkanImage curFoam = _foamWorld[_foamCur];

        _device.TransitionImageLayout(cmd, curFoam.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 2);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _foamUpdPipe);
        VkDescriptorSet fuSet = _foamUpdSets[_foamCur];
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _foamUpdPipeLayout, 0, 1, &fuSet, 0, null);
        _device.DeviceApi.vkCmdDispatch(cmd, FoamWorldRes / 8, FoamWorldRes / 8, 2);

        _device.TransitionImageLayout(cmd, curFoam.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Color, 0, 1, 0, 2);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _arr16MipsPipe);
        VkDescriptorSet[] fmSets = _foamMipsSets[_foamCur];
        for (int m = 1; m < FoamWorldMips; m++)
        {
            uint s = (uint)Math.Max(1, FoamWorldRes >> m);
            _device.TransitionImageLayout(cmd, curFoam.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 2);

            VkDescriptorSet fm = fmSets[m - 1];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _arr16MipsPipeLayout, 0, 1, &fm, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (s + 7) / 8, (s + 7) / 8, 2);

            _device.TransitionImageLayout(cmd, curFoam.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.FragmentShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 2);
        }
    }

    private void EncodeBloomCompute(VkCommandBuffer cmd)
    {
        uint bw = Math.Max(1u, _screenW >> 1);
        uint bh = Math.Max(1u, _screenH >> 1);

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _bloomDownPipe);
        for (int m = 0; m < _bloomLevels; m++)
        {
            uint srcW = m == 0 ? _screenW : Math.Max(1u, bw >> (m - 1));
            uint srcH = m == 0 ? _screenH : Math.Max(1u, bh >> (m - 1));
            uint dstW = Math.Max(1u, bw >> m);
            uint dstH = Math.Max(1u, bh >> m);

            _device.TransitionImageLayout(cmd, _bloomTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 1);

            var push = new WaterBloomPush { Texel = new Vector4(1.0f / srcW, 1.0f / srcH, m == 0 ? 1.0f : 0.0f, 0.0f) };
            _device.DeviceApi.vkCmdPushConstants(cmd, _bloomDownPipeLayout, VkShaderStageFlags.Compute, 0, (uint)sizeof(WaterBloomPush), &push);
            VkDescriptorSet ds = _bloomDownSets[m];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _bloomDownPipeLayout, 0, 1, &ds, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (dstW + 7) / 8, (dstH + 7) / 8, 1);

            _device.TransitionImageLayout(cmd, _bloomTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.ComputeShader, VkPipelineStageFlags2.ComputeShader | VkPipelineStageFlags2.FragmentShader,
                VkImageAspectFlags.Color, (uint)m, 1, 0, 1);
        }

        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Compute, _bloomUpPipe);
        for (int m = _bloomLevels - 1, idx = 0; m > 0; m--, idx++)
        {
            uint sw = Math.Max(1u, bw >> m);
            uint sh = Math.Max(1u, bh >> m);
            uint dstW = Math.Max(1u, bw >> (m - 1));
            uint dstH = Math.Max(1u, bh >> (m - 1));

            _device.TransitionImageLayout(cmd, _bloomUpTex.Handle, VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.General,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.ShaderWrite, VkPipelineStageFlags2.AllCommands, VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)(m - 1), 1, 0, 1);

            var push = new WaterBloomPush { Texel = new Vector4(1.0f / sw, 1.0f / sh, 1.0f, 1.0f) };
            _device.DeviceApi.vkCmdPushConstants(cmd, _bloomUpPipeLayout, VkShaderStageFlags.Compute, 0, (uint)sizeof(WaterBloomPush), &push);
            VkDescriptorSet us = _bloomUpSets[idx];
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Compute, _bloomUpPipeLayout, 0, 1, &us, 0, null);
            _device.DeviceApi.vkCmdDispatch(cmd, (dstW + 7) / 8, (dstH + 7) / 8, 1);

            _device.TransitionImageLayout(cmd, _bloomUpTex.Handle, VkImageLayout.General, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.ShaderWrite, VkAccessFlags2.ShaderRead, VkPipelineStageFlags2.ComputeShader,
                m - 1 == 0 ? VkPipelineStageFlags2.FragmentShader : VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Color, (uint)(m - 1), 1, 0, 1);
        }
    }

    private void WriteFrameUniforms(
        in Vector3 camPos,
        in Vector3 fwd,
        float fovYRad,
        float aspect,
        uint width,
        uint height,
        float time)
    {
        float tanY = MathF.Tan(fovYRad * 0.5f);
        float tanX = tanY * aspect;
        const float near = 0.05f;

        Vector3 right = Vector3.Cross(fwd, Vector3.UnitY);
        if (right.LengthSquared() < 1e-6f)
            right = Vector3.UnitX;
        else
            right = Vector3.Normalize(right);
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, fwd));

        // Camera-relative view matrix
        Matrix4x4 view = new(
            right.X, up.X, -fwd.X, 0.0f,
            right.Y, up.Y, -fwd.Y, 0.0f,
            right.Z, up.Z, -fwd.Z, 0.0f,
            0.0f,    0.0f,  0.0f,  1.0f);

        // Reverse-Z infinite perspective projection with Vulkan Y-flip (-1/tanY)
        Matrix4x4 proj = new(
            1.0f / tanX, 0.0f,         0.0f, 0.0f,
            0.0f,       -1.0f / tanY,  0.0f, 0.0f,
            0.0f,        0.0f,         0.0f, -1.0f,
            0.0f,        0.0f,         near, 0.0f);

        _viewProj = view * proj;

        float se = Config.SunElevDeg * Deg2Rad;
        float sa = Config.SunAzimDeg * Deg2Rad;
        Vector3 sunDir = new(MathF.Sin(sa) * MathF.Cos(se), MathF.Sin(se), -MathF.Cos(sa) * MathF.Cos(se));

        var f = new WaterFrameUbo
        {
            ViewProj = _viewProj,
            CamPos = new Vector4(camPos, time),
            CamRight = new Vector4(right * tanX, 0.0f),
            CamUp = new Vector4(up * tanY, 0.0f),
            CamFwd = new Vector4(fwd, 0.0f),
            SunDir = new Vector4(sunDir, 14.0f),
            Screen = new Vector4(width, height, 1.0f / width, 1.0f / height),
            CascL0 = new Vector4(CascL[0], CascL[1], CascL[2], CascL[3]),
            CascL1 = new Vector4(CascL[4], CascL[5], 0.0f, 0.0f),
            CascInvL0 = new Vector4(1.0f / CascL[0], 1.0f / CascL[1], 1.0f / CascL[2], 1.0f / CascL[3]),
            CascInvL1 = new Vector4(1.0f / CascL[4], 1.0f / CascL[5], 0.0f, 0.0f),
            WindP0 = new Vector4(MathF.Cos(Config.WindDirDeg * Deg2Rad), MathF.Sin(Config.WindDirDeg * Deg2Rad), Config.WindSpeed, 0.0f),
            WindP1 = Vector4.Zero,
            LodP = new Vector4(Lod0Range, GridQuads, FoamLevelSizes[0], FoamLevelSizes[1]),
            Post = new Vector4(Config.Exposure, Config.Bloom, _frameIndex, Config.DebugMode),
            Atmo = new Vector4(Config.Haze, MathF.Max(camPos.Y, 10.0f) * 0.001f, Config.Veil, 0.9f),
            WaterCol = new Vector4(0.016f * Config.Turbidity, 0.080f * Config.Turbidity, 0.096f * Config.Turbidity, 0.0024f),
            SssCol = new Vector4(0.035f, 0.120f, 0.085f, 2.6f),
            FoamP = new Vector4(0.36f + 0.12f * Config.Foam, 2.5f, 1.0f, 1.0f),
            FogExt = new Vector4(
                (5.802e-3f + 4.40e-3f * Config.Haze) * 1e-3f,
                (13.558e-3f + 4.40e-3f * Config.Haze) * 1e-3f,
                (33.1e-3f + 4.40e-3f * Config.Haze) * 1e-3f,
                1.1e-4f),
            CloudP = new Vector4(1.5f, Config.Clouds, 2.2f, time)
        };
        _frameUbo.Write(f);
    }

    private void WriteSimUniforms(float simTime, float dt)
    {
        Span<float> kMin = stackalloc float[8];
        Span<float> kMax = stackalloc float[8];
        for (int c = 0; c < Cascades; c++)
        {
            float L = CascL[c];
            kMin[c] = c == 0 ? MathF.PI / L : (2.0f * MathF.PI * 6.0f) / L;
            kMax[c] = c < Cascades - 1 ? (2.0f * MathF.PI * 6.0f) / CascL[c + 1] : (MathF.PI * FftSize / L) * 0.98f;
        }
        for (int c = 1; c < Cascades; c++)
            kMin[c] = kMax[c - 1];

        float ks = 2.0f * MathF.PI / Config.SwellLength;
        var s = new WaterSimUbo
        {
            L0 = new Vector4(CascL[0], CascL[1], CascL[2], CascL[3]),
            L1 = new Vector4(CascL[4], CascL[5], 0.0f, 0.0f),
            KMin0 = new Vector4(kMin[0], kMin[1], kMin[2], kMin[3]),
            KMin1 = new Vector4(kMin[4], kMin[5], 0.0f, 0.0f),
            KMax0 = new Vector4(kMax[0], kMax[1], kMax[2], kMax[3]),
            KMax1 = new Vector4(kMax[4], kMax[5], 0.0f, 0.0f),
            FoamDecay0 = Vector4.Zero,
            FoamDecay1 = Vector4.Zero,
            FoamThresh0 = Vector4.Zero,
            FoamThresh1 = Vector4.Zero,
            Wind = new Vector4(Config.WindSpeed, Config.WindDirDeg * Deg2Rad, Config.FetchKm * 1000.0f, 3.3f),
            Swell = new Vector4(Config.SwellHs, Config.SwellDirDeg * Deg2Rad, MathF.Sqrt(9.81f * ks), Config.SwellSpread),
            Misc = new Vector4(Config.Choppiness, 0.0012f, LoopPeriodS, 1.0f),
            TimeP = new Vector4(simTime, dt, 2.2f, 1.0f)
        };
        _simUbo.Write(s);
    }

    private void WriteFoamUniforms(in Vector3 camPos, float dt)
    {
        float ts0 = FoamLevelSizes[0] / FoamWorldRes;
        float ts1 = FoamLevelSizes[1] / FoamWorldRes;

        int cx0 = (int)MathF.Floor(camPos.X / ts0);
        int cz0 = (int)MathF.Floor(camPos.Z / ts0);
        int cx1 = (int)MathF.Floor(camPos.X / ts1);
        int cz1 = (int)MathF.Floor(camPos.Z / ts1);

        var snap0 = new WaterInt4(cx0, cz0, _foamFirst ? cx0 + 100_000 : _foamPrevSnap[0], _foamFirst ? cz0 + 100_000 : _foamPrevSnap[1]);
        var snap1 = new WaterInt4(cx1, cz1, _foamFirst ? cx1 + 100_000 : _foamPrevSnap[2], _foamFirst ? cz1 + 100_000 : _foamPrevSnap[3]);
        _foamPrevSnap[0] = cx0; _foamPrevSnap[1] = cz0;
        _foamPrevSnap[2] = cx1; _foamPrevSnap[3] = cz1;
        _foamFirst = false;

        float drift = 0.03f * Config.WindSpeed;
        var u = new WaterFoamUbo
        {
            Snap0 = snap0,
            Snap1 = snap1,
            P0 = new Vector4(ts0, ts1, dt, 0.22f),
            P1 = new Vector4(0.52f + 0.16f * Config.Foam, 2.0f, 1.0f, 0.0f),
            CascL0 = new Vector4(CascL[0], CascL[1], CascL[2], CascL[3]),
            CascL1 = new Vector4(CascL[4], CascL[5], 0.0f, 0.0f),
            CascInvL0 = new Vector4(1.0f / CascL[0], 1.0f / CascL[1], 1.0f / CascL[2], 1.0f / CascL[3]),
            CascInvL1 = new Vector4(1.0f / CascL[4], 1.0f / CascL[5], 0.0f, 0.0f),
            Drift = new Vector4(MathF.Cos(Config.WindDirDeg * Deg2Rad) * drift, MathF.Sin(Config.WindDirDeg * Deg2Rad) * drift, 0.0f, 0.0f)
        };
        _foamUbo.Write(u);
    }

    // ---- CDLOD quadtree node selection ----
    private bool SphereHit(double x0, double z0, double size, double r)
    {
        const double HB = 4.0;
        double dx = Math.Max(x0 - _ccx, Math.Max(0.0, _ccx - (x0 + size)));
        double dz = Math.Max(z0 - _ccz, Math.Max(0.0, _ccz - (z0 + size)));
        double dy = Math.Max(-HB - _ccy, Math.Max(0.0, _ccy - HB));
        return dx * dx + dy * dy + dz * dz <= r * r;
    }

    private bool InFrustum(double x0, double z0, double size)
    {
        const double HB = 4.0;
        const double XB = 4.0;
        double minx = x0 - XB - _ccx, maxx = x0 + size + XB - _ccx;
        double minz = z0 - XB - _ccz, maxz = z0 + size + XB - _ccz;
        double miny = -HB - _ccy, maxy = HB - _ccy;
        for (int p = 0; p < 16; p += 4)
        {
            double a = _planes[p], b = _planes[p + 1], c = _planes[p + 2], d = _planes[p + 3];
            double px = a > 0.0 ? maxx : minx;
            double py = b > 0.0 ? maxy : miny;
            double pz = c > 0.0 ? maxz : minz;
            if (a * px + b * py + c * pz + d < 0.0)
                return false;
        }
        return true;
    }

    private void AddNode(double x0, double z0, double size, int lod)
    {
        if (_nodeCount >= MaxNodes) return;
        _instCpu[_nodeCount++] = new Vector4((float)x0, (float)z0, (float)size, lod);
    }

    private bool SelectNode(double x0, double z0, double size, int lod)
    {
        if (!SphereHit(x0, z0, size, _ranges[lod])) return false;
        if (!SphereHit(x0, z0, size, MaxDist) || !InFrustum(x0, z0, size)) return true;
        if (lod == 0 || !SphereHit(x0, z0, size, _ranges[lod - 1]))
        {
            AddNode(x0, z0, size, lod);
            return true;
        }
        double h = size * 0.5;
        for (int i = 0; i < 4; i++)
        {
            double nx = x0 + (i & 1) * h;
            double nz = z0 + (i >> 1) * h;
            if (!SelectNode(nx, nz, h, lod - 1))
            {
                if (SphereHit(nx, nz, h, MaxDist) && InFrustum(nx, nz, h))
                    AddNode(nx, nz, h, lod - 1);
            }
        }
        return true;
    }

    private void SelectCdlodNodes(in Vector3 camPos)
    {
        _nodeCount = 0;
        _ccx = camPos.X;
        _ccy = camPos.Y;
        _ccz = camPos.Z;

        // Extract left, right, bottom, top frustum planes from _viewProj
        ReadOnlySpan<float> m = stackalloc float[16]
        {
            _viewProj.M11, _viewProj.M12, _viewProj.M13, _viewProj.M14,
            _viewProj.M21, _viewProj.M22, _viewProj.M23, _viewProj.M24,
            _viewProj.M31, _viewProj.M32, _viewProj.M33, _viewProj.M34,
            _viewProj.M41, _viewProj.M42, _viewProj.M43, _viewProj.M44
        };
        for (int i = 0; i < 4; i++)
        {
            int r = i >> 1;
            int s = (i & 1) != 0 ? -1 : 1;
            _planes[i * 4] = m[3] + s * m[r];
            _planes[i * 4 + 1] = m[7] + s * m[4 + r];
            _planes[i * 4 + 2] = m[11] + s * m[8 + r];
            _planes[i * 4 + 3] = m[15] + s * m[12 + r];
        }

        int top = LodCount - 1;
        double ts = LeafSize * Math.Pow(2.0, top);
        int x0 = (int)Math.Floor((_ccx - MaxDist) / ts);
        int x1 = (int)Math.Floor((_ccx + MaxDist) / ts);
        int z0 = (int)Math.Floor((_ccz - MaxDist) / ts);
        int z1 = (int)Math.Floor((_ccz + MaxDist) / ts);

        for (int zi = z0; zi <= z1; zi++)
        {
            for (int xi = x0; xi <= x1; xi++)
            {
                SelectNode(xi * ts, zi * ts, ts, top);
            }
        }
        Config.ActiveNodes = _nodeCount;
    }

    private void DisposeScreenTargets()
    {
        var api = _device.DeviceApi;
        if (_bloomDownSets.Length > 0)
        {
            fixed (VkDescriptorSet* p = _bloomDownSets)
                api.vkFreeDescriptorSets(_device.DescriptorPool, (uint)_bloomDownSets.Length, p);
            _bloomDownSets = [];
        }
        if (_bloomUpSets.Length > 0)
        {
            fixed (VkDescriptorSet* p = _bloomUpSets)
                api.vkFreeDescriptorSets(_device.DescriptorPool, (uint)_bloomUpSets.Length, p);
            _bloomUpSets = [];
        }

        _colorMs?.Dispose(); _colorMs = null;
        _depthMs?.Dispose(); _depthMs = null;
        _hdrResolve?.Dispose();
        _bloomTex?.Dispose();
        _bloomUpTex?.Dispose();
    }

    public void Dispose()
    {
        _device.WaitIdle();
        DisposeScreenTargets();

        var api = _device.DeviceApi;
        void DestroyPipe(VkPipeline p, VkPipelineLayout pl, VkDescriptorSetLayout l)
        {
            if (p != VkPipeline.Null) api.vkDestroyPipeline(p);
            if (pl != VkPipelineLayout.Null) api.vkDestroyPipelineLayout(pl);
            if (l != VkDescriptorSetLayout.Null) api.vkDestroyDescriptorSetLayout(l);
        }

        DestroyPipe(_initPipe, _initPipeLayout, _initLayout);
        DestroyPipe(_evolvePipe, _evolvePipeLayout, _evolveLayout);
        DestroyPipe(_rowsPipe, _rowsPipeLayout, _rowsLayout);
        DestroyPipe(_colsPipe, _colsPipeLayout, _colsLayout);
        DestroyPipe(_simMipsPipe, _simMipsPipeLayout, _simMipsLayout);
        DestroyPipe(_foamUpdPipe, _foamUpdPipeLayout, _foamUpdLayout);
        DestroyPipe(_arr16MipsPipe, _arr16MipsPipeLayout, _arr16MipsLayout);
        DestroyPipe(_transPipe, _transPipeLayout, _transLayout);
        DestroyPipe(_msPipe, _msPipeLayout, _msLayout);
        DestroyPipe(_skyViewPipe, _skyViewPipeLayout, _skyViewLayout);
        DestroyPipe(_envPipe, _envPipeLayout, _envLayout);
        DestroyPipe(_cubeMipsPipe, _cubeMipsPipeLayout, _cubeMipsLayout);
        DestroyPipe(_sunVisPipe, _sunVisPipeLayout, _sunVisLayout);
        DestroyPipe(_probePipe, _probePipeLayout, _probeLayout);
        DestroyPipe(_bloomDownPipe, _bloomDownPipeLayout, _bloomDownLayout);
        DestroyPipe(_bloomUpPipe, _bloomUpPipeLayout, _bloomUpLayout);
        DestroyPipe(_oceanPipe, _oceanPipeLayout, _oceanLayout);
        DestroyPipe(_skyBgPipe, _skyBgPipeLayout, _skyBgLayout);
        DestroyPipe(_compositePipe, _compositePipeLayout, _compositeLayout);

        if (_sampRepeatAniso != VkSampler.Null) api.vkDestroySampler(_sampRepeatAniso);

        _gridIndexBuf.Dispose();
        foreach (var b in _instBuffers) b.Dispose();
        foreach (var b in _probeReadBuffers) b.Dispose();
        _probeOutBuf.Dispose();
        _sunVisBuf.Dispose();
        _frameUbo.Dispose();
        _atmoUbo.Dispose();
        _foamUbo.Dispose();
        _simUbo.Dispose();
        _h0Buf.Dispose();
        _specA.Dispose();
        _specB.Dispose();
        _tmpA.Dispose();
        _tmpB.Dispose();

        _dispTex.Dispose();
        _derivTex.Dispose();
        _momTex.Dispose();
        _foamTex.Dispose();
        _foamWorld[0].Dispose();
        _foamWorld[1].Dispose();
        _transLut.Dispose();
        _msLut.Dispose();
        _skyLut.Dispose();
        _envTex.Dispose();
    }
}
