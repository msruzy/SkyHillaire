// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImGuiNET;
using SDL;
using Vortice.ShaderCompiler;
using static SDL.SDL_EventType;
using static SDL.SDL_Scancode;
using static Vortice.Vulkan.Vulkan;

namespace Vortice.Vulkan;

public sealed unsafe class ImGuiController : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly Window _window;
    private readonly nint _imguiContext;

    private VulkanImage? _fontImage;
    private VkDescriptorSetLayout _descriptorSetLayout;
    private VkDescriptorSet _fontDescriptorSet;
    private VkPipelineLayout _pipelineLayout;
    private VkPipeline _pipeline;

    private VulkanBuffer?[] _vertexBuffers;
    private VulkanBuffer?[] _indexBuffers;

    private const int MaxFramesInFlight = 4;

    public ImGuiController(GraphicsDevice device, Window window, ShaderCompilerHelper shaderCompiler, VkFormat colorFormat)
    {
        _device = device;
        _window = window;

        _imguiContext = ImGui.CreateContext();
        ImGui.SetCurrentContext(_imguiContext);

        ImGuiIOPtr io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        io.BackendFlags |= ImGuiBackendFlags.HasMouseCursors | ImGuiBackendFlags.RendererHasVtxOffset;

        float scale = MathF.Max(1.0f, window.DisplayScale);
        ImGui.StyleColorsDark();
        ImGuiStylePtr style = ImGui.GetStyle();
        style.WindowRounding = 6.0f;
        style.FrameRounding = 4.0f;
        style.GrabRounding = 4.0f;
        style.ScrollbarRounding = 4.0f;
        style.WindowBorderSize = 1.0f;
        style.FrameBorderSize = 0.0f;
        style.Colors[(int)ImGuiCol.WindowBg] = new Vector4(0.06f, 0.07f, 0.09f, 0.88f);
        style.Colors[(int)ImGuiCol.Header] = new Vector4(0.18f, 0.28f, 0.44f, 0.65f);
        style.Colors[(int)ImGuiCol.HeaderHovered] = new Vector4(0.24f, 0.38f, 0.58f, 0.80f);
        style.Colors[(int)ImGuiCol.FrameBg] = new Vector4(0.12f, 0.14f, 0.18f, 0.90f);
        style.Colors[(int)ImGuiCol.Button] = new Vector4(0.18f, 0.32f, 0.52f, 0.85f);
        style.Colors[(int)ImGuiCol.ButtonHovered] = new Vector4(0.25f, 0.44f, 0.70f, 1.0f);
        style.ScaleAllSizes(scale);

        io.Fonts.AddFontDefault();
        io.FontGlobalScale = scale;

        _vertexBuffers = new VulkanBuffer?[MaxFramesInFlight];
        _indexBuffers = new VulkanBuffer?[MaxFramesInFlight];

        CreateDeviceResources(shaderCompiler, colorFormat);
    }

    private void CreateDeviceResources(ShaderCompilerHelper shaderCompiler, VkFormat colorFormat)
    {
        ImGuiIOPtr io = ImGui.GetIO();
        io.Fonts.GetTexDataAsRGBA32(out byte* pixels, out int texWidth, out int texHeight, out int bytesPerPixel);

        _fontImage = new VulkanImage(
            _device,
            (uint)texWidth,
            (uint)texHeight,
            1,
            VkFormat.R8G8B8A8Unorm,
            VkImageUsageFlags.Sampled | VkImageUsageFlags.TransferDst);

        ReadOnlySpan<byte> pixelSpan = new(pixels, texWidth * texHeight * bytesPerPixel);
        _fontImage.UploadData(pixelSpan, VkImageLayout.ShaderReadOnlyOptimal);
        io.Fonts.SetTexID((nint)_fontImage.View.Handle);
        io.Fonts.ClearTexData();

        VkDescriptorSetLayoutBinding binding = new()
        {
            binding = 0,
            descriptorType = VkDescriptorType.CombinedImageSampler,
            descriptorCount = 1,
            stageFlags = VkShaderStageFlags.Fragment
        };
        VkDescriptorSetLayoutCreateInfo setLayoutInfo = new()
        {
            bindingCount = 1,
            pBindings = &binding
        };
        _device.DeviceApi.vkCreateDescriptorSetLayout(&setLayoutInfo, null, out _descriptorSetLayout).CheckResult();

        VkDescriptorSetLayout setLayout = _descriptorSetLayout;
        VkDescriptorSetAllocateInfo allocInfo = new()
        {
            descriptorPool = _device.DescriptorPool,
            descriptorSetCount = 1,
            pSetLayouts = &setLayout
        };
        fixed (VkDescriptorSet* pFontSet = &_fontDescriptorSet)
        {
            _device.DeviceApi.vkAllocateDescriptorSets(&allocInfo, pFontSet).CheckResult();
        }

        VkDescriptorImageInfo imageInfo = new()
        {
            sampler = _device.LinearClampSampler,
            imageView = _fontImage.View,
            imageLayout = VkImageLayout.ShaderReadOnlyOptimal
        };
        VkWriteDescriptorSet writeSet = new()
        {
            dstSet = _fontDescriptorSet,
            dstBinding = 0,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.CombinedImageSampler,
            pImageInfo = &imageInfo
        };
        _device.DeviceApi.vkUpdateDescriptorSets(writeSet);

        VkPushConstantRange pushConstant = new()
        {
            stageFlags = VkShaderStageFlags.Vertex,
            offset = 0,
            size = (uint)sizeof(PushConstants)
        };
        VkPipelineLayoutCreateInfo pipelineLayoutInfo = new()
        {
            setLayoutCount = 1,
            pSetLayouts = &setLayout,
            pushConstantRangeCount = 1,
            pPushConstantRanges = &pushConstant
        };
        _device.DeviceApi.vkCreatePipelineLayout(&pipelineLayoutInfo, null, out _pipelineLayout).CheckResult();

        VkShaderModule vertShader = shaderCompiler.CreateShaderModule(_device, "imgui/imgui.vert", ShaderKind.VertexShader);
        VkShaderModule fragShader = shaderCompiler.CreateShaderModule(_device, "imgui/imgui.frag", ShaderKind.FragmentShader);

        VkUtf8ReadOnlyString entryPoint = "main"u8;
        VkPipelineShaderStageCreateInfo* stages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = vertShader, pName = entryPoint },
            new() { stage = VkShaderStageFlags.Fragment, module = fragShader, pName = entryPoint }
        };

        VkVertexInputBindingDescription bindingDesc = new((uint)sizeof(ImDrawVert), VkVertexInputRate.Vertex);
        VkVertexInputAttributeDescription* attrDescs = stackalloc VkVertexInputAttributeDescription[3]
        {
            new(0, VkFormat.R32G32Sfloat, 0),
            new(1, VkFormat.R32G32Sfloat, 8),
            new(2, VkFormat.R8G8B8A8Unorm, 16)
        };

        VkPipelineVertexInputStateCreateInfo vertexInput = new()
        {
            vertexBindingDescriptionCount = 1,
            pVertexBindingDescriptions = &bindingDesc,
            vertexAttributeDescriptionCount = 3,
            pVertexAttributeDescriptions = attrDescs
        };

        VkPipelineInputAssemblyStateCreateInfo inputAssembly = new(VkPrimitiveTopology.TriangleList);
        VkPipelineViewportStateCreateInfo viewportState = new(1, 1);

        VkPipelineRasterizationStateCreateInfo rasterization = VkPipelineRasterizationStateCreateInfo.CullNone;
        VkPipelineMultisampleStateCreateInfo multisample = VkPipelineMultisampleStateCreateInfo.Default;
        VkPipelineDepthStencilStateCreateInfo depthStencil = VkPipelineDepthStencilStateCreateInfo.Default;

        VkPipelineColorBlendAttachmentState blendAttachment = new()
        {
            blendEnable = true,
            srcColorBlendFactor = VkBlendFactor.SrcAlpha,
            dstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
            colorBlendOp = VkBlendOp.Add,
            srcAlphaBlendFactor = VkBlendFactor.One,
            dstAlphaBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
            alphaBlendOp = VkBlendOp.Add,
            colorWriteMask = VkColorComponentFlags.All
        };
        VkPipelineColorBlendStateCreateInfo colorBlend = new(1, &blendAttachment);

        VkDynamicState* dynStates = stackalloc VkDynamicState[2] { VkDynamicState.Viewport, VkDynamicState.Scissor };
        VkPipelineDynamicStateCreateInfo dynamicState = new()
        {
            dynamicStateCount = 2,
            pDynamicStates = dynStates
        };

        VkPipelineRenderingCreateInfo renderingInfo = new()
        {
            colorAttachmentCount = 1,
            pColorAttachmentFormats = &colorFormat
        };

        VkGraphicsPipelineCreateInfo pipelineInfo = new()
        {
            pNext = &renderingInfo,
            stageCount = 2,
            pStages = stages,
            pVertexInputState = &vertexInput,
            pInputAssemblyState = &inputAssembly,
            pViewportState = &viewportState,
            pRasterizationState = &rasterization,
            pMultisampleState = &multisample,
            pDepthStencilState = &depthStencil,
            pColorBlendState = &colorBlend,
            pDynamicState = &dynamicState,
            layout = _pipelineLayout
        };

        _device.DeviceApi.vkCreateGraphicsPipeline(pipelineInfo, out _pipeline).CheckResult();

        _device.DeviceApi.vkDestroyShaderModule(vertShader);
        _device.DeviceApi.vkDestroyShaderModule(fragShader);
    }

    public bool WantCaptureMouse => ImGui.GetIO().WantCaptureMouse;
    public bool WantCaptureKeyboard => ImGui.GetIO().WantCaptureKeyboard;

    public void ProcessEvent(in SDL_Event evt)
    {
        ImGuiIOPtr io = ImGui.GetIO();
        switch ((SDL_EventType)evt.type)
        {
            case SDL_EVENT_MOUSE_MOTION:
                io.AddMousePosEvent(evt.motion.x, evt.motion.y);
                break;

            case SDL_EVENT_MOUSE_BUTTON_DOWN:
            case SDL_EVENT_MOUSE_BUTTON_UP:
            {
                int mouseButton = evt.button.button switch
                {
                    1 => 0, // Left
                    2 => 2, // Middle
                    3 => 1, // Right
                    4 => 3,
                    5 => 4,
                    _ => -1
                };
                if (mouseButton >= 0)
                {
                    io.AddMouseButtonEvent(mouseButton, evt.button.down);
                }
                break;
            }

            case SDL_EVENT_MOUSE_WHEEL:
                io.AddMouseWheelEvent(evt.wheel.x, evt.wheel.y);
                break;

            case SDL_EVENT_KEY_DOWN:
            case SDL_EVENT_KEY_UP:
            {
                bool down = evt.key.down;
                ImGuiKey key = MapScancode(evt.key.scancode);
                if (key != ImGuiKey.None)
                {
                    io.AddKeyEvent(key, down);
                }
                if (evt.key.scancode == SDL_SCANCODE_LCTRL || evt.key.scancode == SDL_SCANCODE_RCTRL)
                    io.AddKeyEvent(ImGuiKey.ReservedForModCtrl, down);
                if (evt.key.scancode == SDL_SCANCODE_LSHIFT || evt.key.scancode == SDL_SCANCODE_RSHIFT)
                    io.AddKeyEvent(ImGuiKey.ReservedForModShift, down);
                if (evt.key.scancode == SDL_SCANCODE_LALT || evt.key.scancode == SDL_SCANCODE_RALT)
                    io.AddKeyEvent(ImGuiKey.ReservedForModAlt, down);
                break;
            }

            case SDL_EVENT_TEXT_INPUT:
            {
                string? text = Marshal.PtrToStringUTF8((nint)evt.text.text);
                if (!string.IsNullOrEmpty(text))
                {
                    io.AddInputCharactersUTF8(text);
                }
                break;
            }
        }
    }

    public void BeginFrame(float deltaSeconds)
    {
        ImGuiIOPtr io = ImGui.GetIO();
        VkExtent2D logical = _window.Extent;
        VkExtent2D pixels = _window.PixelExtent;

        io.DisplaySize = new Vector2(Math.Max(1, logical.width), Math.Max(1, logical.height));
        io.DisplayFramebufferScale = new Vector2(
            logical.width > 0 ? (float)pixels.width / logical.width : 1.0f,
            logical.height > 0 ? (float)pixels.height / logical.height : 1.0f);
        io.DeltaTime = MathF.Max(deltaSeconds, 1e-4f);

        ImGui.NewFrame();
    }

    public void Render(VkCommandBuffer commandBuffer, VkImageView targetView, VkExtent2D extent, uint frameIndex)
    {
        ImGui.Render();
        ImDrawDataPtr drawData = ImGui.GetDrawData();
        if (drawData.CmdListsCount == 0 || drawData.TotalVtxCount == 0)
            return;

        uint slot = frameIndex % MaxFramesInFlight;
        uint vtxBytes = (uint)(drawData.TotalVtxCount * sizeof(ImDrawVert));
        uint idxBytes = (uint)(drawData.TotalIdxCount * sizeof(ushort));

        if (_vertexBuffers[slot] == null || _vertexBuffers[slot]!.ByteSize < vtxBytes)
        {
            _vertexBuffers[slot]?.Dispose();
            _vertexBuffers[slot] = new VulkanBuffer(_device, Math.Max(vtxBytes, 65536), VkBufferUsageFlags.VertexBuffer, true);
        }

        if (_indexBuffers[slot] == null || _indexBuffers[slot]!.ByteSize < idxBytes)
        {
            _indexBuffers[slot]?.Dispose();
            _indexBuffers[slot] = new VulkanBuffer(_device, Math.Max(idxBytes, 65536), VkBufferUsageFlags.IndexBuffer, true);
        }

        var vtxDst = (ImDrawVert*)_vertexBuffers[slot]!.MappedPtr;
        var idxDst = (ushort*)_indexBuffers[slot]!.MappedPtr;

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            ImDrawListPtr cmdList = drawData.CmdLists[n];
            Buffer.MemoryCopy((void*)cmdList.VtxBuffer.Data, vtxDst, vtxBytes, cmdList.VtxBuffer.Size * sizeof(ImDrawVert));
            Buffer.MemoryCopy((void*)cmdList.IdxBuffer.Data, idxDst, idxBytes, cmdList.IdxBuffer.Size * sizeof(ushort));
            vtxDst += cmdList.VtxBuffer.Size;
            idxDst += cmdList.IdxBuffer.Size;
        }

        VkRenderingAttachmentInfo colorAttachment = new()
        {
            imageView = targetView,
            imageLayout = VkImageLayout.ColorAttachmentOptimal,
            loadOp = VkAttachmentLoadOp.Load,
            storeOp = VkAttachmentStoreOp.Store
        };

        VkRenderingInfo renderingInfo = new()
        {
            renderArea = new VkRect2D(VkOffset2D.Zero, extent),
            layerCount = 1,
            colorAttachmentCount = 1,
            pColorAttachments = &colorAttachment
        };

        _device.DeviceApi.vkCmdBeginRendering(commandBuffer, &renderingInfo);
        _device.DeviceApi.vkCmdBindPipeline(commandBuffer, VkPipelineBindPoint.Graphics, _pipeline);

        VkViewport viewport = new(0, 0, extent.width, extent.height, 0, 1);
        _device.DeviceApi.vkCmdSetViewport(commandBuffer, 0, viewport);

        PushConstants pc = new()
        {
            Scale = new Vector2(2.0f / drawData.DisplaySize.X, 2.0f / drawData.DisplaySize.Y),
            Translate = new Vector2(
                -1.0f - drawData.DisplayPos.X * (2.0f / drawData.DisplaySize.X),
                -1.0f - drawData.DisplayPos.Y * (2.0f / drawData.DisplaySize.Y))
        };
        _device.DeviceApi.vkCmdPushConstants(commandBuffer, _pipelineLayout, VkShaderStageFlags.Vertex, 0, (uint)sizeof(PushConstants), &pc);

        VkDescriptorSet set = _fontDescriptorSet;
        _device.DeviceApi.vkCmdBindDescriptorSets(commandBuffer, VkPipelineBindPoint.Graphics, _pipelineLayout, 0, 1, &set, 0, null);
        _device.DeviceApi.vkCmdBindVertexBuffer(commandBuffer, 0, _vertexBuffers[slot]!.Handle);
        _device.DeviceApi.vkCmdBindIndexBuffer(commandBuffer, _indexBuffers[slot]!.Handle, 0, VkIndexType.Uint16);

        Vector2 clipOff = drawData.DisplayPos;
        Vector2 clipScale = drawData.FramebufferScale;
        int globalVtxOffset = 0;
        int globalIdxOffset = 0;

        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            ImDrawListPtr cmdList = drawData.CmdLists[n];
            for (int cmdi = 0; cmdi < cmdList.CmdBuffer.Size; cmdi++)
            {
                ImDrawCmdPtr pcmd = cmdList.CmdBuffer[cmdi];
                Vector4 clipRect = new(
                    (pcmd.ClipRect.X - clipOff.X) * clipScale.X,
                    (pcmd.ClipRect.Y - clipOff.Y) * clipScale.Y,
                    (pcmd.ClipRect.Z - clipOff.X) * clipScale.X,
                    (pcmd.ClipRect.W - clipOff.Y) * clipScale.Y);

                if (clipRect.X < extent.width && clipRect.Y < extent.height && clipRect.Z >= 0.0f && clipRect.W >= 0.0f)
                {
                    int x = Math.Max(0, (int)clipRect.X);
                    int y = Math.Max(0, (int)clipRect.Y);
                    int w = Math.Max(0, (int)(clipRect.Z - x));
                    int h = Math.Max(0, (int)(clipRect.W - y));
                    VkRect2D scissor = new(x, y, (uint)w, (uint)h);
                    _device.DeviceApi.vkCmdSetScissor(commandBuffer, 0, scissor);
                    _device.DeviceApi.vkCmdDrawIndexed(
                        commandBuffer,
                        pcmd.ElemCount,
                        1,
                        pcmd.IdxOffset + (uint)globalIdxOffset,
                        (int)pcmd.VtxOffset + globalVtxOffset,
                        0);
                }
            }
            globalIdxOffset += cmdList.IdxBuffer.Size;
            globalVtxOffset += cmdList.VtxBuffer.Size;
        }

        _device.DeviceApi.vkCmdEndRendering(commandBuffer);
    }

    private static ImGuiKey MapScancode(SDL_Scancode scancode) => scancode switch
    {
        SDL_SCANCODE_TAB => ImGuiKey.Tab,
        SDL_SCANCODE_LEFT => ImGuiKey.LeftArrow,
        SDL_SCANCODE_RIGHT => ImGuiKey.RightArrow,
        SDL_SCANCODE_UP => ImGuiKey.UpArrow,
        SDL_SCANCODE_DOWN => ImGuiKey.DownArrow,
        SDL_SCANCODE_PAGEUP => ImGuiKey.PageUp,
        SDL_SCANCODE_PAGEDOWN => ImGuiKey.PageDown,
        SDL_SCANCODE_HOME => ImGuiKey.Home,
        SDL_SCANCODE_END => ImGuiKey.End,
        SDL_SCANCODE_INSERT => ImGuiKey.Insert,
        SDL_SCANCODE_DELETE => ImGuiKey.Delete,
        SDL_SCANCODE_BACKSPACE => ImGuiKey.Backspace,
        SDL_SCANCODE_SPACE => ImGuiKey.Space,
        SDL_SCANCODE_RETURN => ImGuiKey.Enter,
        SDL_SCANCODE_ESCAPE => ImGuiKey.Escape,
        SDL_SCANCODE_A => ImGuiKey.A,
        SDL_SCANCODE_C => ImGuiKey.C,
        SDL_SCANCODE_V => ImGuiKey.V,
        SDL_SCANCODE_X => ImGuiKey.X,
        SDL_SCANCODE_Y => ImGuiKey.Y,
        SDL_SCANCODE_Z => ImGuiKey.Z,
        SDL_SCANCODE_LCTRL => ImGuiKey.LeftCtrl,
        SDL_SCANCODE_RCTRL => ImGuiKey.RightCtrl,
        SDL_SCANCODE_LSHIFT => ImGuiKey.LeftShift,
        SDL_SCANCODE_RSHIFT => ImGuiKey.RightShift,
        SDL_SCANCODE_LALT => ImGuiKey.LeftAlt,
        SDL_SCANCODE_RALT => ImGuiKey.RightAlt,
        _ => ImGuiKey.None
    };

    public void Dispose()
    {
        _device.WaitIdle();
        for (int i = 0; i < MaxFramesInFlight; i++)
        {
            _vertexBuffers[i]?.Dispose();
            _indexBuffers[i]?.Dispose();
        }
        _fontImage?.Dispose();
        if (_pipeline != VkPipeline.Null) _device.DeviceApi.vkDestroyPipeline(_pipeline);
        if (_pipelineLayout != VkPipelineLayout.Null) _device.DeviceApi.vkDestroyPipelineLayout(_pipelineLayout);
        if (_descriptorSetLayout != VkDescriptorSetLayout.Null) _device.DeviceApi.vkDestroyDescriptorSetLayout(_descriptorSetLayout);
        ImGui.DestroyContext(_imguiContext);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PushConstants
    {
        public Vector2 Scale;
        public Vector2 Translate;
    }
}
