using System.Numerics;
using System.Runtime.InteropServices;
using SDL;
using Vortice.ShaderCompiler;
using Vortice.Vulkan;
using PmndrsSky.Core;
using PmndrsSky.Sky;
using PmndrsSky.Water;
using static SDL.SDL_EventType;
using static SDL.SDL_Scancode;
using static Vortice.Vulkan.Vulkan;

namespace PmndrsSky.Demos;

[StructLayout(LayoutKind.Sequential)]
internal struct ObjectPush
{
    public Matrix4x4 Model;
    public Vector4 BaseColor_Roughness; // rgb = linear color, a = roughness
    public Vector4 MaterialParams;      // x = metallic, y = checkerScale, z = receiveShadow, w = pad
}

[StructLayout(LayoutKind.Sequential)]
internal struct ShadowPush
{
    public Matrix4x4 LightViewProj;
    public Matrix4x4 Model;
}

public sealed unsafe class PmndrsSkyApp : Application
{
    private const uint ShadowMapSize = 2048;

    private GraphicsDevice _device = null!;
    private ShaderCompilerHelper _compiler = null!;
    private SkySystem _sky = null!;
    private SceneAssets _assets = null!;
    private ImGuiController _imgui = null!;

    private VulkanImage _hdrSceneColor = null!;
    private VulkanImage _hdrSceneDepth = null!;
    private VulkanImage _shadowMap = null!;
    private VulkanBuffer _sceneCamUbo = null!;

    // PBR scene pipeline
    private VkDescriptorSetLayout _pbrLayout;
    private VkPipelineLayout _pbrPipeLayout;
    private VkPipeline _pbrPipe;
    private VkDescriptorSet _pbrSet;

    // Shadow depth pipeline
    private VkPipelineLayout _shadowPipeLayout;
    private VkPipeline _shadowPipe;

    // Grounded skybox pipeline (Demo 15)
    private VkDescriptorSetLayout _groundedLayout;
    private VkPipelineLayout _groundedPipeLayout;
    private VkPipeline _groundedPipe;
    private VkDescriptorSet _groundedSet;

    private readonly OrbitFlyCamera _camera = new();
    private readonly SkyEditorUI _ui = new();
    private DemoSceneData _activeScene = null!;
    private WaterOceanDemo? _waterDemo;

    // Input & timing
    private readonly HashSet<SDL_Scancode> _pressedKeys = [];
    private bool _leftDrag;
    private bool _rightDrag;
    private bool _middleDrag;
    private float _lastDt = 1.0f / 60.0f;
    private double _fpsAccum;
    private int _fpsFrames;
    private double _fpsDisplay = 60.0;

    public override string Name => "PmndrsSky — C# + Vortice.Vulkan + SDL3 + ImGui (All 17 Demos)";

    private readonly DemoId _startupDemo;

    public PmndrsSkyApp(DemoId startupDemo = DemoId.BakedSpheres) : base(1600, 900)
    {
        _startupDemo = startupDemo;
    }

    protected override void Initialize()
    {
        _device = new GraphicsDevice(Name, enableValidation: true, MainWindow);
        _compiler = new ShaderCompilerHelper();

        VkExtent2D extent = _device.Swapchain.Extent;
        _sky = new SkySystem(_device, _compiler, extent.width, extent.height);
        _assets = new SceneAssets(_device);
        _imgui = new ImGuiController(_device, MainWindow, _compiler, _device.Swapchain.Format);

        _sceneCamUbo = new VulkanBuffer(_device, (uint)sizeof(SceneCameraUbo), VkBufferUsageFlags.UniformBuffer, true);
        _shadowMap = new VulkanImage(
            _device, ShadowMapSize, ShadowMapSize, 1,
            SkySystem.DepthFormat,
            VkImageUsageFlags.DepthStencilAttachment | VkImageUsageFlags.Sampled,
            VkImageType.Image2D, VkImageViewType.Image2D, 1, 1,
            VkImageCreateFlags.None, VkImageAspectFlags.Depth);

        VkCommandBuffer initCmd = _device.BeginSingleTimeCommands();
        _device.TransitionImageLayout(
            initCmd, _shadowMap.Handle,
            VkImageLayout.Undefined, VkImageLayout.ShaderReadOnlyOptimal,
            0, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.AllCommands,
            VkImageAspectFlags.Depth);
        _device.EndSingleTimeCommands(initCmd);

        CreateScenePipelines();
        CreateOrResizeHdrTargets(extent.width, extent.height);
        SelectDemo(_startupDemo);
    }

    private void SelectDemo(DemoId id)
    {
        _device.WaitIdle();
        _activeScene?.DisposeCustomMeshes();
        _activeScene = DemoScenes.Build(id, _assets, _sky, _camera);
        if (id == DemoId.HtmlWaterEffect)
        {
            VkExtent2D ext = _device.Swapchain.Extent;
            _waterDemo ??= new WaterOceanDemo(_device, _compiler, ext.width, ext.height);
            _waterDemo.ResetSimulationState();
        }
        else
        {
            _sky.UpdateCelestialState(0.0, _camera.PlanetAltitudeM);
        }
    }

    private void CreateScenePipelines()
    {
        VkVertexInputBindingDescription binding = new((uint)sizeof(MeshVertex), VkVertexInputRate.Vertex);
        VkVertexInputAttributeDescription* attrs = stackalloc VkVertexInputAttributeDescription[3]
        {
            new(0, VkFormat.R32G32B32Sfloat, 0),
            new(1, VkFormat.R32G32B32Sfloat, 12),
            new(2, VkFormat.R32G32Sfloat, 24)
        };
        VkPipelineVertexInputStateCreateInfo vertexInput = new()
        {
            vertexBindingDescriptionCount = 1,
            pVertexBindingDescriptions = &binding,
            vertexAttributeDescriptionCount = 3,
            pVertexAttributeDescriptions = attrs
        };
        VkPipelineInputAssemblyStateCreateInfo inputAssembly = new(VkPrimitiveTopology.TriangleList);
        VkPipelineViewportStateCreateInfo viewportState = new(1, 1);
        VkPipelineMultisampleStateCreateInfo multisample = VkPipelineMultisampleStateCreateInfo.Default;
        VkDynamicState* dynStates = stackalloc VkDynamicState[2] { VkDynamicState.Viewport, VkDynamicState.Scissor };
        VkPipelineDynamicStateCreateInfo dynamicState = new()
        {
            dynamicStateCount = 2,
            pDynamicStates = dynStates
        };
        VkUtf8ReadOnlyString entry = "main"u8;

        // 1. PBR Scene Pipeline
        _pbrLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(1, VkDescriptorType.UniformBuffer, 1, VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(2, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment),
            VulkanPipelineUtils.Binding(3, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _pbrPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(
            _device, _pbrLayout, (uint)sizeof(ObjectPush), VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment);
        _pbrSet = VulkanPipelineUtils.AllocateSet(_device, _pbrLayout);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _pbrSet, 0, _sky.AtmosphereUboBuffer);
        VulkanPipelineUtils.WriteUniformBuffer(_device, _pbrSet, 1, _sceneCamUbo);
        VulkanPipelineUtils.WriteCombinedImage(_device, _pbrSet, 2, _sky.PmremCube.View, _device.LinearClampSampler);
        VulkanPipelineUtils.WriteCombinedImage(_device, _pbrSet, 3, _shadowMap.View, _device.ShadowCompareSampler);

        VkShaderModule pbrVert = _compiler.CreateShaderModule(_device, "scene/pbr_scene.vert", ShaderKind.VertexShader);
        VkShaderModule pbrFrag = _compiler.CreateShaderModule(_device, "scene/pbr_scene.frag", ShaderKind.FragmentShader);
        VkPipelineShaderStageCreateInfo* pbrStages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = pbrVert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = pbrFrag, pName = entry }
        };
        VkPipelineRasterizationStateCreateInfo pbrRaster = new()
        {
            polygonMode = VkPolygonMode.Fill,
            cullMode = VkCullModeFlags.Back,
            frontFace = VkFrontFace.CounterClockwise,
            lineWidth = 1.0f
        };
        VkPipelineDepthStencilStateCreateInfo pbrDepth = new()
        {
            depthTestEnable = true,
            depthWriteEnable = true,
            depthCompareOp = VkCompareOp.LessOrEqual
        };
        VkPipelineColorBlendAttachmentState pbrBlendAtt = new()
        {
            blendEnable = false,
            colorWriteMask = VkColorComponentFlags.All
        };
        VkPipelineColorBlendStateCreateInfo pbrBlend = new(1, &pbrBlendAtt);
        VkFormat hdrColorFmt = SkySystem.HdrFormat;
        VkPipelineRenderingCreateInfo pbrRenderInfo = new()
        {
            colorAttachmentCount = 1,
            pColorAttachmentFormats = &hdrColorFmt,
            depthAttachmentFormat = SkySystem.DepthFormat
        };
        VkGraphicsPipelineCreateInfo pbrPipeInfo = new()
        {
            pNext = &pbrRenderInfo,
            stageCount = 2,
            pStages = pbrStages,
            pVertexInputState = &vertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &pbrRaster,
            pMultisampleState = &multisample,
            pDepthStencilState = &pbrDepth,
            pColorBlendState = &pbrBlend,
            pDynamicState = &dynamicState,
            layout = _pbrPipeLayout
        };
        _device.DeviceApi.vkCreateGraphicsPipeline(pbrPipeInfo, out _pbrPipe).CheckResult();
        _device.DeviceApi.vkDestroyShaderModule(pbrVert);
        _device.DeviceApi.vkDestroyShaderModule(pbrFrag);

        // 2. Shadow Depth Pipeline
        VkPushConstantRange shadRange = new()
        {
            stageFlags = VkShaderStageFlags.Vertex,
            offset = 0,
            size = (uint)sizeof(ShadowPush)
        };
        VkPipelineLayoutCreateInfo shadPipeLayoutInfo = new()
        {
            setLayoutCount = 0,
            pushConstantRangeCount = 1,
            pPushConstantRanges = &shadRange
        };
        _device.DeviceApi.vkCreatePipelineLayout(&shadPipeLayoutInfo, null, out _shadowPipeLayout).CheckResult();

        VkShaderModule shadVert = _compiler.CreateShaderModule(_device, "scene/shadow_depth.vert", ShaderKind.VertexShader);
        VkShaderModule shadFrag = _compiler.CreateShaderModule(_device, "scene/shadow_depth.frag", ShaderKind.FragmentShader);
        VkPipelineShaderStageCreateInfo* shadStages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = shadVert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = shadFrag, pName = entry }
        };
        VkPipelineRasterizationStateCreateInfo shadRaster = new()
        {
            polygonMode = VkPolygonMode.Fill,
            cullMode = VkCullModeFlags.Back,
            frontFace = VkFrontFace.CounterClockwise,
            depthBiasEnable = true,
            depthBiasConstantFactor = 1.5f,
            depthBiasSlopeFactor = 1.8f,
            lineWidth = 1.0f
        };
        VkPipelineRenderingCreateInfo shadRenderInfo = new()
        {
            colorAttachmentCount = 0,
            depthAttachmentFormat = SkySystem.DepthFormat
        };
        VkGraphicsPipelineCreateInfo shadPipeInfo = new()
        {
            pNext = &shadRenderInfo,
            stageCount = 2,
            pStages = shadStages,
            pVertexInputState = &vertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &shadRaster,
            pMultisampleState = &multisample,
            pDepthStencilState = &pbrDepth,
            pColorBlendState = null,
            pDynamicState = &dynamicState,
            layout = _shadowPipeLayout
        };
        _device.DeviceApi.vkCreateGraphicsPipeline(shadPipeInfo, out _shadowPipe).CheckResult();
        _device.DeviceApi.vkDestroyShaderModule(shadVert);
        _device.DeviceApi.vkDestroyShaderModule(shadFrag);

        // 3. Grounded Skybox Pipeline (Demo 15)
        _groundedLayout = VulkanPipelineUtils.CreateLayout(_device,
            VulkanPipelineUtils.Binding(0, VkDescriptorType.CombinedImageSampler, 1, VkShaderStageFlags.Fragment));
        _groundedPipeLayout = VulkanPipelineUtils.CreatePipelineLayout(
            _device, _groundedLayout, (uint)sizeof(GroundedSkyboxPush), VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment);
        _groundedSet = VulkanPipelineUtils.AllocateSet(_device, _groundedLayout);
        VulkanPipelineUtils.WriteCombinedImage(_device, _groundedSet, 0, _sky.SkyCube.View, _device.LinearClampSampler);

        VkShaderModule gVert = _compiler.CreateShaderModule(_device, "sky/grounded_skybox.vert", ShaderKind.VertexShader);
        VkShaderModule gFrag = _compiler.CreateShaderModule(_device, "sky/grounded_skybox.frag", ShaderKind.FragmentShader);
        VkPipelineShaderStageCreateInfo* gStages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = gVert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = gFrag, pName = entry }
        };
        VkPipelineDepthStencilStateCreateInfo gDepth = new()
        {
            depthTestEnable = true,
            depthWriteEnable = false,
            depthCompareOp = VkCompareOp.LessOrEqual
        };
        VkGraphicsPipelineCreateInfo gPipeInfo = new()
        {
            pNext = &pbrRenderInfo,
            stageCount = 2,
            pStages = gStages,
            pVertexInputState = &vertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &pbrRaster,
            pMultisampleState = &multisample,
            pDepthStencilState = &gDepth,
            pColorBlendState = &pbrBlend,
            pDynamicState = &dynamicState,
            layout = _groundedPipeLayout
        };
        _device.DeviceApi.vkCreateGraphicsPipeline(gPipeInfo, out _groundedPipe).CheckResult();
        _device.DeviceApi.vkDestroyShaderModule(gVert);
        _device.DeviceApi.vkDestroyShaderModule(gFrag);
    }

    private void CreateOrResizeHdrTargets(uint width, uint height)
    {
        if (width == 0 || height == 0) return;

        _hdrSceneColor?.Dispose();
        _hdrSceneDepth?.Dispose();

        _hdrSceneColor = new VulkanImage(
            _device, width, height, 1, SkySystem.HdrFormat,
            VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.Sampled);

        _hdrSceneDepth = new VulkanImage(
            _device, width, height, 1, SkySystem.DepthFormat,
            VkImageUsageFlags.DepthStencilAttachment | VkImageUsageFlags.Sampled,
            VkImageType.Image2D, VkImageViewType.Image2D, 1, 1,
            VkImageCreateFlags.None, VkImageAspectFlags.Depth);

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        _device.TransitionImageLayout(
            cmd, _hdrSceneColor.Handle,
            VkImageLayout.Undefined, VkImageLayout.ShaderReadOnlyOptimal,
            0, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.FragmentShader);
        _device.TransitionImageLayout(
            cmd, _hdrSceneDepth.Handle,
            VkImageLayout.Undefined, VkImageLayout.ShaderReadOnlyOptimal,
            0, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.FragmentShader,
            VkImageAspectFlags.Depth);
        _device.EndSingleTimeCommands(cmd);

        _sky.ResizeScreenTargets(width, height);
        _sky.BindSceneTargets(_hdrSceneColor.View, _hdrSceneDepth.View, _shadowMap.View);
        _waterDemo?.ResizeScreenTargets(width, height);
    }

    protected override void OnResize(int width, int height)
    {
        _device?.RequestResize();
    }

    protected override void OnEvent(in SDL_Event evt)
    {
        _imgui?.ProcessEvent(evt);
        bool wantMouse = _imgui != null && _imgui.WantCaptureMouse;
        bool wantKbd = _imgui != null && _imgui.WantCaptureKeyboard;

        switch ((SDL_EventType)evt.type)
        {
            case SDL_EVENT_MOUSE_BUTTON_DOWN:
                if (!wantMouse)
                {
                    if (evt.button.button == 1) _leftDrag = true;
                    else if (evt.button.button == 3) _rightDrag = true;
                    else if (evt.button.button == 2) _middleDrag = true;
                }
                break;

            case SDL_EVENT_MOUSE_BUTTON_UP:
                if (evt.button.button == 1) _leftDrag = false;
                else if (evt.button.button == 3) _rightDrag = false;
                else if (evt.button.button == 2) _middleDrag = false;
                break;

            case SDL_EVENT_MOUSE_MOTION:
                if (!wantMouse && (_leftDrag || _rightDrag || _middleDrag))
                {
                    bool pan = _middleDrag || _pressedKeys.Contains(SDL_SCANCODE_LSHIFT) || _pressedKeys.Contains(SDL_SCANCODE_RSHIFT);
                    _camera.OnDrag(evt.motion.xrel, evt.motion.yrel, pan && _camera.Mode == CameraControlMode.Orbit);
                }
                break;

            case SDL_EVENT_MOUSE_WHEEL:
                if (!wantMouse)
                {
                    _camera.OnWheel(evt.wheel.y);
                }
                break;

            case SDL_EVENT_KEY_DOWN:
                _pressedKeys.Add(evt.key.scancode);
                if (!wantKbd)
                {
                    HandleKeyShortcut(evt.key.scancode);
                }
                break;

            case SDL_EVENT_KEY_UP:
                _pressedKeys.Remove(evt.key.scancode);
                break;
        }
    }

    private void HandleKeyShortcut(SDL_Scancode key)
    {
        switch (key)
        {
            case SDL_SCANCODE_H:
                _ui.ShowInspector = !_ui.ShowInspector;
                break;
            case SDL_SCANCODE_SPACE:
                _activeScene.AutoPlayTime = !_activeScene.AutoPlayTime;
                break;
            case SDL_SCANCODE_LEFTBRACKET:
                SelectDemo((DemoId)(((int)_activeScene.Id - 1 + DemoCatalog.All.Length) % DemoCatalog.All.Length));
                break;
            case SDL_SCANCODE_RIGHTBRACKET:
                SelectDemo((DemoId)(((int)_activeScene.Id + 1) % DemoCatalog.All.Length));
                break;
            case >= SDL_SCANCODE_1 and <= SDL_SCANCODE_9:
            {
                int idx = key - SDL_SCANCODE_1;
                if (idx < DemoCatalog.All.Length)
                    SelectDemo((DemoId)idx);
                break;
            }
        }
    }

    protected override void OnTick(double deltaTimeSeconds, double totalTimeSeconds)
    {
        float dt = (float)deltaTimeSeconds;
        _lastDt = dt;
        _fpsAccum += deltaTimeSeconds;
        _fpsFrames++;
        if (_fpsAccum >= 0.4)
        {
            _fpsDisplay = _fpsFrames / _fpsAccum;
            _fpsAccum = 0.0;
            _fpsFrames = 0;
        }

        bool isWaterDemo = _activeScene.Id == DemoId.HtmlWaterEffect;

        // Time animation (PmndrsSky demos only)
        if (!isWaterDemo && _activeScene.AutoPlayTime)
        {
            _sky.Config.TimeOfDay = (_sky.Config.TimeOfDay + dt * _activeScene.TimeSpeedHoursPerSec) % 24.0f;
            _sky.MarkSunDirty();
        }

        // Camera movement from tracked pressed keys
        bool wantKbd = _imgui.WantCaptureKeyboard;
        float fwd = (!wantKbd && (_pressedKeys.Contains(SDL_SCANCODE_W) || _pressedKeys.Contains(SDL_SCANCODE_UP))) ? 1.0f : 0.0f;
        if (!wantKbd && (_pressedKeys.Contains(SDL_SCANCODE_S) || _pressedKeys.Contains(SDL_SCANCODE_DOWN))) fwd -= 1.0f;
        float right = (!wantKbd && (_pressedKeys.Contains(SDL_SCANCODE_D) || _pressedKeys.Contains(SDL_SCANCODE_RIGHT))) ? 1.0f : 0.0f;
        if (!wantKbd && (_pressedKeys.Contains(SDL_SCANCODE_A) || _pressedKeys.Contains(SDL_SCANCODE_LEFT))) right -= 1.0f;
        float up = (!wantKbd && _pressedKeys.Contains(SDL_SCANCODE_E)) ? 1.0f : 0.0f;
        if (!wantKbd && _pressedKeys.Contains(SDL_SCANCODE_Q)) up -= 1.0f;
        bool boost = !wantKbd && (_pressedKeys.Contains(SDL_SCANCODE_LSHIFT) || _pressedKeys.Contains(SDL_SCANCODE_RSHIFT));

        _camera.Update(dt, fwd, right, up, boost, _sky.Config, _activeScene.DriveDescentExposure);
        if (!isWaterDemo)
        {
            _sky.UpdateCelestialState(totalTimeSeconds, _camera.PlanetAltitudeM);
        }

        // Build ImGui frame
        _imgui.BeginFrame(dt);
        _ui.Draw(_activeScene, _sky, _camera, _fpsDisplay, SelectDemo, () =>
        {
            Log.Info($"[PmndrsSky] Demo={_activeScene.Id} Preset={_sky.Config.Preset} Time={_sky.Config.TimeOfDay:F2}h " +
                     $"Elev={_sky.EvaluatedSunElevationDeg:F1}deg Az={_sky.EvaluatedSunAzimuthDeg:F1}deg " +
                     $"Turb={_sky.Config.Turbidity:F2} Post={_sky.Config.PostMode} TM={_sky.Config.ToneMapper}");
        }, _waterDemo);

        _device.RenderFrame(
            (cmd, swapImg, swapView, extent, frameIdx) => RenderScene(cmd, swapImg, swapView, extent, frameIdx),
            (w, h) => CreateOrResizeHdrTargets(w, h));
    }

    private void RenderScene(VkCommandBuffer cmd, VkImage swapImg, VkImageView swapView, VkExtent2D extent, uint frameIdx)
    {
        if (_activeScene.Id == DemoId.HtmlWaterEffect && _waterDemo != null)
        {
            _device.TransitionImageLayout(
                cmd, swapImg,
                VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal,
                0, VkAccessFlags2.ColorAttachmentWrite,
                VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.ColorAttachmentOutput);

            _waterDemo.UpdateAndRender(cmd, swapView, extent, frameIdx, _lastDt, _camera);
            _imgui.Render(cmd, swapView, extent, frameIdx);

            _device.TransitionImageLayout(
                cmd, swapImg,
                VkImageLayout.ColorAttachmentOptimal, VkImageLayout.PresentSrcKHR,
                VkAccessFlags2.ColorAttachmentWrite, 0,
                VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.BottomOfPipe);
            return;
        }

        float aspect = extent.height > 0 ? (float)extent.width / extent.height : 1.0f;
        _camera.BuildMatrices(aspect, out _, out _, out Matrix4x4 viewProj, out Matrix4x4 invProj, out Matrix4x4 camWorld, out Matrix4x4 viewProjNoTrans);

        bool forceApLut = _activeScene.LutViewer is LutViewKind.AerialPerspectiveRgb or LutViewKind.AerialPerspectiveAlpha;
        _sky.UpdateCameraAndBake(cmd, invProj, camWorld, _camera.Position, _camera.NearPlane, _camera.FarPlane, forceApLut);

        // Transition swapchain image to ColorAttachmentOptimal
        _device.TransitionImageLayout(
            cmd, swapImg,
            VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal,
            0, VkAccessFlags2.ColorAttachmentWrite,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.ColorAttachmentOutput);

        if (_activeScene.LutViewer != LutViewKind.None)
        {
            _sky.RenderLutViewer(cmd, extent, swapView, _activeScene.LutViewer, _activeScene.LutSliceIndex, _activeScene.LutGain);
            _imgui.Render(cmd, swapView, extent, frameIdx);
            _device.TransitionImageLayout(
                cmd, swapImg,
                VkImageLayout.ColorAttachmentOptimal, VkImageLayout.PresentSrcKHR,
                VkAccessFlags2.ColorAttachmentWrite, 0,
                VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.BottomOfPipe);
            return;
        }

        // Compute directional shadow light matrix
        Vector3 shadowDir = _activeScene.MoonCastsShadow ? _sky.MoonDirection : _sky.SunDirection;
        if (shadowDir.Y < 0.03f)
        {
            shadowDir = Vector3.Normalize(new Vector3(shadowDir.X, 0.03f, shadowDir.Z));
        }
        Vector3 lightUp = MathF.Abs(Vector3.Dot(shadowDir, Vector3.UnitY)) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        float dist = _activeScene.ShadowVolumeFar * 0.5f;
        Matrix4x4 lightView = Matrix4x4.CreateLookAt(_activeScene.ShadowTarget + shadowDir * dist, _activeScene.ShadowTarget, lightUp);
        float orthoSpan = _activeScene.ShadowVolumeHalfExtent * 2.0f;
        Matrix4x4 lightProj = Matrix4x4.CreateOrthographic(orthoSpan, orthoSpan, 1.0f, _activeScene.ShadowVolumeFar);
        lightProj.M22 = -lightProj.M22;
        Matrix4x4 lightViewProj = lightView * lightProj;

        _sceneCamUbo.Write(new SceneCameraUbo
        {
            ViewProj = viewProj,
            LightViewProj = lightViewProj,
            CameraPos_PmremMaxMip = new Vector4(_camera.Position, SkySystem.PmremMipCount - 1),
            SunLightColor_Intensity = new Vector4(_sky.SunLightColor, _sky.SunLightIntensity),
            MoonLightColor_Intensity = new Vector4(_sky.MoonLightColor, _sky.MoonLightIntensity),
            AmbientSky_Intensity = new Vector4(_sky.AmbientSkyColor, _sky.AmbientIntensity),
            AmbientGround_Pad = new Vector4(_sky.AmbientGroundColor, _activeScene.MoonCastsShadow ? 1.0f : 0.0f)
        });

        bool needShadowPass = _activeScene.CastShadows ||
                              (_sky.Config.PostMode == PostProcessMode.AerialPerspectiveHaze && _sky.Config.ShadowedHazeShafts);

        // Pass 1: Directional Shadow Map
        if (needShadowPass)
        {
            _device.TransitionImageLayout(
                cmd, _shadowMap.Handle,
                VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.DepthStencilAttachmentOptimal,
                VkAccessFlags2.ShaderRead, VkAccessFlags2.DepthStencilAttachmentWrite,
                VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader,
                VkPipelineStageFlags2.EarlyFragmentTests,
                VkImageAspectFlags.Depth);

            VkRenderingAttachmentInfo shadDepthAtt = new()
            {
                imageView = _shadowMap.View,
                imageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
                loadOp = VkAttachmentLoadOp.Clear,
                storeOp = VkAttachmentStoreOp.Store,
                clearValue = new VkClearValue(1.0f, 0)
            };
            VkExtent2D shadExtent = new(ShadowMapSize, ShadowMapSize);
            VkRenderingInfo shadRender = new()
            {
                renderArea = new VkRect2D(VkOffset2D.Zero, shadExtent),
                layerCount = 1,
                pDepthAttachment = &shadDepthAtt
            };

            _device.DeviceApi.vkCmdBeginRendering(cmd, &shadRender);
            if (_activeScene.CastShadows)
            {
                _device.DeviceApi.vkCmdSetViewport(cmd, 0, new VkViewport(0, 0, ShadowMapSize, ShadowMapSize, 0, 1));
                _device.DeviceApi.vkCmdSetScissor(cmd, 0, new VkRect2D(VkOffset2D.Zero, shadExtent));
                _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _shadowPipe);

                foreach (var obj in _activeScene.Objects)
                {
                    if (!obj.CastShadow) continue;
                    var sp = new ShadowPush { LightViewProj = lightViewProj, Model = obj.Model };
                    _device.DeviceApi.vkCmdPushConstants(cmd, _shadowPipeLayout, VkShaderStageFlags.Vertex, 0, (uint)sizeof(ShadowPush), &sp);
                    _device.DeviceApi.vkCmdBindVertexBuffer(cmd, 0, obj.Mesh.VertexBuffer.Handle);
                    _device.DeviceApi.vkCmdBindIndexBuffer(cmd, obj.Mesh.IndexBuffer.Handle, 0, VkIndexType.Uint32);
                    _device.DeviceApi.vkCmdDrawIndexed(cmd, obj.Mesh.IndexCount, 1, 0, 0, 0);
                }
            }

            _device.DeviceApi.vkCmdEndRendering(cmd);

            _device.TransitionImageLayout(
                cmd, _shadowMap.Handle,
                VkImageLayout.DepthStencilAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
                VkAccessFlags2.DepthStencilAttachmentWrite, VkAccessFlags2.ShaderRead,
                VkPipelineStageFlags2.LateFragmentTests,
                VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader,
                VkImageAspectFlags.Depth);
        }

        // Pass 2: HDR Offscreen Scene + GroundedSkybox / SkyDome + Starfield
        _device.TransitionImageLayout(
            cmd, _hdrSceneColor.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.ColorAttachmentOptimal,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.ColorAttachmentWrite,
            VkPipelineStageFlags2.FragmentShader, VkPipelineStageFlags2.ColorAttachmentOutput);
        _device.TransitionImageLayout(
            cmd, _hdrSceneDepth.Handle,
            VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.DepthStencilAttachmentOptimal,
            VkAccessFlags2.ShaderRead, VkAccessFlags2.DepthStencilAttachmentWrite,
            VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader,
            VkPipelineStageFlags2.EarlyFragmentTests,
            VkImageAspectFlags.Depth);

        VkRenderingAttachmentInfo hdrColorAtt = new()
        {
            imageView = _hdrSceneColor.View,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Clear,
            storeOp = VkAttachmentStoreOp.Store,
            clearValue = new VkClearValue(0, 0, 0, 1)
        };
        VkRenderingAttachmentInfo hdrDepthAtt = new()
        {
            imageView = _hdrSceneDepth.View,
            imageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Clear,
            storeOp = VkAttachmentStoreOp.Store,
            clearValue = new VkClearValue(1.0f, 0)
        };
        VkRenderingInfo hdrRender = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &hdrColorAtt,
            pDepthAttachment = &hdrDepthAtt
        };

        _device.DeviceApi.vkCmdBeginRendering(cmd, &hdrRender);
        _device.DeviceApi.vkCmdSetViewport(cmd, 0, new VkViewport(0, 0, extent.width, extent.height, 0, 1));
        _device.DeviceApi.vkCmdSetScissor(cmd, 0, new VkRect2D(VkOffset2D.Zero, extent));

        if (_activeScene.UseGroundedSkybox)
        {
            _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _groundedPipe);
            VkDescriptorSet gSet = _groundedSet;
            _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _groundedPipeLayout, 0, 1, &gSet, 0, null);
            var gPush = new GroundedSkyboxPush
            {
                ViewProj = viewProj,
                CameraPos = new Vector4(_camera.Position, 0.0f),
                Params = new Vector4(
                    _activeScene.GroundedHeight,
                    _activeScene.GroundedRadius,
                    _activeScene.GroundedReflective ? 1.0f : 0.0f,
                    1.0f)
            };
            _device.DeviceApi.vkCmdPushConstants(
                cmd, _groundedPipeLayout,
                VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment,
                0, (uint)sizeof(GroundedSkyboxPush), &gPush);
            _device.DeviceApi.vkCmdBindVertexBuffer(cmd, 0, _assets.SkyboxSphereMesh.VertexBuffer.Handle);
            _device.DeviceApi.vkCmdBindIndexBuffer(cmd, _assets.SkyboxSphereMesh.IndexBuffer.Handle, 0, VkIndexType.Uint32);
            _device.DeviceApi.vkCmdDrawIndexed(cmd, _assets.SkyboxSphereMesh.IndexCount, 1, 0, 0, 0);
        }

        // Opaque PBR scene geometry
        _device.DeviceApi.vkCmdBindPipeline(cmd, VkPipelineBindPoint.Graphics, _pbrPipe);
        VkDescriptorSet pSet = _pbrSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(cmd, VkPipelineBindPoint.Graphics, _pbrPipeLayout, 0, 1, &pSet, 0, null);
        foreach (var obj in _activeScene.Objects)
        {
            var push = new ObjectPush
            {
                Model = obj.Model,
                BaseColor_Roughness = new Vector4(obj.Color, obj.Roughness),
                MaterialParams = new Vector4(obj.Metallic, obj.CheckerScale, obj.ReceiveShadow ? 1.0f : 0.0f, 0.0f)
            };
            _device.DeviceApi.vkCmdPushConstants(
                cmd, _pbrPipeLayout,
                VkShaderStageFlags.Vertex | VkShaderStageFlags.Fragment,
                0, (uint)sizeof(ObjectPush), &push);
            _device.DeviceApi.vkCmdBindVertexBuffer(cmd, 0, obj.Mesh.VertexBuffer.Handle);
            _device.DeviceApi.vkCmdBindIndexBuffer(cmd, obj.Mesh.IndexBuffer.Handle, 0, VkIndexType.Uint32);
            _device.DeviceApi.vkCmdDrawIndexed(cmd, obj.Mesh.IndexCount, 1, 0, 0, 0);
        }

        if (_activeScene.RenderSkyDome)
        {
            _sky.RenderSkyAndStars(cmd, extent, viewProjNoTrans, MainWindow.DisplayScale);
        }

        _device.DeviceApi.vkCmdEndRendering(cmd);

        _device.TransitionImageLayout(
            cmd, _hdrSceneColor.Handle,
            VkImageLayout.ColorAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.ColorAttachmentWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.FragmentShader);
        _device.TransitionImageLayout(
            cmd, _hdrSceneDepth.Handle,
            VkImageLayout.DepthStencilAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
            VkAccessFlags2.DepthStencilAttachmentWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.LateFragmentTests,
            VkPipelineStageFlags2.FragmentShader | VkPipelineStageFlags2.ComputeShader,
            VkImageAspectFlags.Depth);

        // Pass 3: Volumetric Shadow-Deficit Light Shafts Compute
        if (needShadowPass)
        {
            _sky.DispatchShadowDeficit(cmd, invProj, camWorld, lightViewProj, _camera.Position);
        }

        // Pass 4: Post-process (AP Haze or Height Fog) + Tonemap + Jimenez Dither -> Swapchain
        _sky.RenderPostAndTonemap(cmd, extent, swapView, invProj, camWorld, _camera.Position);

        // Pass 5: ImGui Overlay
        _imgui.Render(cmd, swapView, extent, frameIdx);

        // Swapchain present transition
        _device.TransitionImageLayout(
            cmd, swapImg,
            VkImageLayout.ColorAttachmentOptimal, VkImageLayout.PresentSrcKHR,
            VkAccessFlags2.ColorAttachmentWrite, 0,
            VkPipelineStageFlags2.ColorAttachmentOutput, VkPipelineStageFlags2.BottomOfPipe);
    }

    public override void Dispose()
    {
        if (_device != null)
        {
            _device.WaitIdle();
            _activeScene?.DisposeCustomMeshes();

            var api = _device.DeviceApi;
            if (_pbrPipe != VkPipeline.Null) api.vkDestroyPipeline(_pbrPipe);
            if (_pbrPipeLayout != VkPipelineLayout.Null) api.vkDestroyPipelineLayout(_pbrPipeLayout);
            if (_pbrLayout != VkDescriptorSetLayout.Null) api.vkDestroyDescriptorSetLayout(_pbrLayout);

            if (_shadowPipe != VkPipeline.Null) api.vkDestroyPipeline(_shadowPipe);
            if (_shadowPipeLayout != VkPipelineLayout.Null) api.vkDestroyPipelineLayout(_shadowPipeLayout);

            if (_groundedPipe != VkPipeline.Null) api.vkDestroyPipeline(_groundedPipe);
            if (_groundedPipeLayout != VkPipelineLayout.Null) api.vkDestroyPipelineLayout(_groundedPipeLayout);
            if (_groundedLayout != VkDescriptorSetLayout.Null) api.vkDestroyDescriptorSetLayout(_groundedLayout);

            _imgui?.Dispose();
            _waterDemo?.Dispose();
            _assets?.Dispose();
            _sky?.Dispose();
            _hdrSceneColor?.Dispose();
            _hdrSceneDepth?.Dispose();
            _shadowMap?.Dispose();
            _sceneCamUbo?.Dispose();
            _compiler?.Dispose();
            _device.Dispose();
        }
        base.Dispose();
    }

    public static void Main(string[] args)
    {
        using var app = new PmndrsSkyApp(ParseStartupDemo(args));
        app.Run();
    }

    private static DemoId ParseStartupDemo(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--demo", StringComparison.OrdinalIgnoreCase) || i + 1 >= args.Length)
                continue;

            string value = args[i + 1];
            if (int.TryParse(value, out int index))
            {
                if (index >= 0 && index < DemoCatalog.All.Length)
                    return DemoCatalog.All[index].Id;

                // Also accept the demo number shown in the UI label (e.g. "17" for HTML Water Effect).
                DemoDescriptor? numbered = DemoCatalog.All.FirstOrDefault(
                    d => d.Label.Split(' ', 2)[0] == index.ToString());
                if (numbered != null)
                    return numbered.Id;
            }

            if (Enum.TryParse<DemoId>(value, ignoreCase: true, out DemoId parsed) && Enum.IsDefined(parsed))
                return parsed;

            DemoDescriptor? match = DemoCatalog.All.FirstOrDefault(
                d => d.Id.ToString().Contains(value, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                return match.Id;

            Log.Warn($"[PmndrsSky] Unknown --demo value '{value}'. Falling back to {DemoId.BakedSpheres}.");
        }

        return DemoId.BakedSpheres;
    }
}
