using Vortice.ShaderCompiler;
using Vortice.Vulkan;
using static Vortice.Vulkan.Vulkan;

namespace PmndrsSky.Sky;

public static unsafe class VulkanPipelineUtils
{
    public static VkDescriptorSetLayoutBinding Binding(
        uint binding,
        VkDescriptorType descriptorType,
        uint descriptorCount,
        VkShaderStageFlags stageFlags) => new()
    {
        binding = binding,
        descriptorType = descriptorType,
        descriptorCount = descriptorCount,
        stageFlags = stageFlags
    };

    public static VkDescriptorSetLayout CreateLayout(GraphicsDevice device, params VkDescriptorSetLayoutBinding[] bindings)
    {
        fixed (VkDescriptorSetLayoutBinding* pBindings = bindings)
        {
            VkDescriptorSetLayoutCreateInfo info = new()
            {
                bindingCount = (uint)bindings.Length,
                pBindings = pBindings
            };
            device.DeviceApi.vkCreateDescriptorSetLayout(&info, null, out VkDescriptorSetLayout layout).CheckResult();
            return layout;
        }
    }

    public static VkDescriptorSet AllocateSet(GraphicsDevice device, VkDescriptorSetLayout layout)
    {
        VkDescriptorSetAllocateInfo info = new()
        {
            descriptorPool = device.DescriptorPool,
            descriptorSetCount = 1,
            pSetLayouts = &layout
        };
        VkDescriptorSet set;
        device.DeviceApi.vkAllocateDescriptorSets(&info, &set).CheckResult();
        return set;
    }

    public static VkPipelineLayout CreatePipelineLayout(
        GraphicsDevice device,
        VkDescriptorSetLayout setLayout,
        uint pushConstantSize = 0,
        VkShaderStageFlags pushStages = VkShaderStageFlags.None)
    {
        VkPushConstantRange range = new()
        {
            stageFlags = pushStages,
            offset = 0,
            size = pushConstantSize
        };
        VkPipelineLayoutCreateInfo info = new()
        {
            setLayoutCount = 1,
            pSetLayouts = &setLayout,
            pushConstantRangeCount = pushConstantSize > 0 ? 1u : 0u,
            pPushConstantRanges = pushConstantSize > 0 ? &range : null
        };
        device.DeviceApi.vkCreatePipelineLayout(&info, null, out VkPipelineLayout layout).CheckResult();
        return layout;
    }

    public static VkPipeline CreateComputePipeline(
        GraphicsDevice device,
        ShaderCompilerHelper compiler,
        string shaderPath,
        VkPipelineLayout layout)
    {
        VkShaderModule mod = compiler.CreateShaderModule(device, shaderPath, ShaderKind.ComputeShader);
        VkUtf8ReadOnlyString entry = "main"u8;

        VkComputePipelineCreateInfo info = new()
        {
            stage = new VkPipelineShaderStageCreateInfo
            {
                stage = VkShaderStageFlags.Compute,
                module = mod,
                pName = entry
            },
            layout = layout
        };
        device.DeviceApi.vkCreateComputePipeline(info, out VkPipeline pipeline).CheckResult();
        device.DeviceApi.vkDestroyShaderModule(mod);
        return pipeline;
    }

    public static VkPipeline CreateFullscreenGraphicsPipeline(
        GraphicsDevice device,
        ShaderCompilerHelper compiler,
        string vertPath,
        string fragPath,
        VkPipelineLayout layout,
        VkFormat colorFormat,
        VkFormat depthFormat = VkFormat.Undefined,
        bool depthTest = false,
        bool depthWrite = false,
        VkCompareOp depthCompare = VkCompareOp.LessOrEqual,
        bool additiveBlend = false)
    {
        VkShaderModule vert = compiler.CreateShaderModule(device, vertPath, ShaderKind.VertexShader);
        VkShaderModule frag = compiler.CreateShaderModule(device, fragPath, ShaderKind.FragmentShader);
        VkUtf8ReadOnlyString entry = "main"u8;

        VkPipelineShaderStageCreateInfo* stages = stackalloc VkPipelineShaderStageCreateInfo[2]
        {
            new() { stage = VkShaderStageFlags.Vertex, module = vert, pName = entry },
            new() { stage = VkShaderStageFlags.Fragment, module = frag, pName = entry }
        };

        VkPipelineVertexInputStateCreateInfo vertexInput = new();
        VkPipelineInputAssemblyStateCreateInfo inputAssembly = new(VkPrimitiveTopology.TriangleList);
        VkPipelineViewportStateCreateInfo viewportState = new(1, 1);
        VkPipelineRasterizationStateCreateInfo rasterization = VkPipelineRasterizationStateCreateInfo.CullNone;
        VkPipelineMultisampleStateCreateInfo multisample = VkPipelineMultisampleStateCreateInfo.Default;

        VkPipelineDepthStencilStateCreateInfo depthStencil = new()
        {
            depthTestEnable = depthTest,
            depthWriteEnable = depthWrite,
            depthCompareOp = depthCompare
        };

        VkPipelineColorBlendAttachmentState blendAttachment = new()
        {
            blendEnable = additiveBlend,
            srcColorBlendFactor = VkBlendFactor.One,
            dstColorBlendFactor = VkBlendFactor.One,
            colorBlendOp = VkBlendOp.Add,
            srcAlphaBlendFactor = VkBlendFactor.One,
            dstAlphaBlendFactor = VkBlendFactor.One,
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
            pColorAttachmentFormats = &colorFormat,
            depthAttachmentFormat = depthFormat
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
            layout = layout
        };

        device.DeviceApi.vkCreateGraphicsPipeline(pipelineInfo, out VkPipeline pipeline).CheckResult();
        device.DeviceApi.vkDestroyShaderModule(vert);
        device.DeviceApi.vkDestroyShaderModule(frag);
        return pipeline;
    }

    public static void WriteCombinedImage(
        GraphicsDevice device,
        VkDescriptorSet set,
        uint binding,
        VkImageView view,
        VkSampler sampler,
        VkImageLayout layout = VkImageLayout.ShaderReadOnlyOptimal)
    {
        VkDescriptorImageInfo imgInfo = new()
        {
            sampler = sampler,
            imageView = view,
            imageLayout = layout
        };
        VkWriteDescriptorSet write = new()
        {
            dstSet = set,
            dstBinding = binding,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.CombinedImageSampler,
            pImageInfo = &imgInfo
        };
        device.DeviceApi.vkUpdateDescriptorSets(write);
    }

    public static void WriteStorageImage(
        GraphicsDevice device,
        VkDescriptorSet set,
        uint binding,
        VkImageView view)
    {
        VkDescriptorImageInfo imgInfo = new()
        {
            imageView = view,
            imageLayout = VkImageLayout.General
        };
        VkWriteDescriptorSet write = new()
        {
            dstSet = set,
            dstBinding = binding,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.StorageImage,
            pImageInfo = &imgInfo
        };
        device.DeviceApi.vkUpdateDescriptorSets(write);
    }

    public static void WriteUniformBuffer(
        GraphicsDevice device,
        VkDescriptorSet set,
        uint binding,
        VulkanBuffer buffer)
    {
        VkDescriptorBufferInfo bufInfo = new()
        {
            buffer = buffer.Handle,
            offset = 0,
            range = buffer.ByteSize
        };
        VkWriteDescriptorSet write = new()
        {
            dstSet = set,
            dstBinding = binding,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.UniformBuffer,
            pBufferInfo = &bufInfo
        };
        device.DeviceApi.vkUpdateDescriptorSets(write);
    }

    public static void WriteStorageBuffer(
        GraphicsDevice device,
        VkDescriptorSet set,
        uint binding,
        VulkanBuffer buffer)
    {
        VkDescriptorBufferInfo bufInfo = new()
        {
            buffer = buffer.Handle,
            offset = 0,
            range = buffer.ByteSize
        };
        VkWriteDescriptorSet write = new()
        {
            dstSet = set,
            dstBinding = binding,
            descriptorCount = 1,
            descriptorType = VkDescriptorType.StorageBuffer,
            pBufferInfo = &bufInfo
        };
        device.DeviceApi.vkUpdateDescriptorSets(write);
    }
}
