// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using SDL;
using static SDL.SDL3;
using static Vortice.Vulkan.Vulkan;
using static Vortice.Vulkan.Vma;

namespace Vortice.Vulkan;

public sealed unsafe class GraphicsDevice : IDisposable
{
    public readonly bool DebugUtils;
    public readonly VkInstance VkInstance;
    public readonly VkInstanceApi InstanceApi;
    private readonly VkDebugUtilsMessengerEXT _debugMessenger = VkDebugUtilsMessengerEXT.Null;
    public readonly VkPhysicalDevice PhysicalDevice;
    public readonly VkDevice VkDevice;
    public readonly VkDeviceApi DeviceApi;
    public readonly VkQueue GraphicsQueue;
    public readonly VkQueue PresentQueue;
    public readonly uint GraphicsQueueFamily;
    public readonly VmaAllocator Allocator;
    public readonly Swapchain Swapchain;
    public readonly VkDescriptorPool DescriptorPool;

    /// <summary>True when the swapchain color format supports 4x MSAA framebuffer attachments.</summary>
    public readonly bool Supports4xMsaa;

    public readonly VkSampler LinearClampSampler;
    public readonly VkSampler LinearRepeatSampler;
    public readonly VkSampler NearestClampSampler;
    public readonly VkSampler ShadowCompareSampler;

    private PerFrame[] _perFrame;
    private uint _frameIndex;
    private readonly List<VkSemaphore> _recycledSemaphores = new();
    private bool _resizeRequested;

    public GraphicsDevice(string applicationName, bool enableValidation, Window window)
    {
        HashSet<VkUtf8String> availableInstanceLayers = new(EnumerateInstanceLayers());
        HashSet<VkUtf8String> availableInstanceExtensions = new(GetInstanceExtensions());

        List<VkUtf8String> instanceExtensions = [];
        uint count;
        byte** strings = SDL_Vulkan_GetInstanceExtensions(&count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> sdlExtSpan = Encoding.UTF8.GetBytes(PtrToStringUTF8(strings[i])!);
            instanceExtensions.Add(sdlExtSpan);
        }

        List<VkUtf8String> instanceLayers = [];
        if (enableValidation)
        {
            GetOptimalValidationLayers(availableInstanceLayers, instanceLayers);
        }

        foreach (VkUtf8String availableExtension in availableInstanceExtensions)
        {
            if (availableExtension == VK_EXT_DEBUG_UTILS_EXTENSION_NAME)
            {
                DebugUtils = true;
                instanceExtensions.Add(VK_EXT_DEBUG_UTILS_EXTENSION_NAME);
            }
            else if (availableExtension == VK_EXT_SWAPCHAIN_COLOR_SPACE_EXTENSION_NAME)
            {
                instanceExtensions.Add(VK_EXT_SWAPCHAIN_COLOR_SPACE_EXTENSION_NAME);
            }
        }

        VkUtf8ReadOnlyString pApplicationName = Encoding.UTF8.GetBytes(applicationName);
        VkUtf8ReadOnlyString pEngineName = "Vortice"u8;

        VkApplicationInfo appInfo = new()
        {
            pApplicationName = pApplicationName,
            applicationVersion = new VkVersion(1, 0, 0),
            pEngineName = pEngineName,
            engineVersion = new VkVersion(1, 0, 0),
            apiVersion = VkVersion.Version_1_3
        };

        using VkStringArray vkLayerNames = new(instanceLayers);
        using VkStringArray vkInstanceExtensions = new(instanceExtensions);

        VkInstanceCreateInfo instanceCreateInfo = new()
        {
            pApplicationInfo = &appInfo,
            enabledLayerCount = vkLayerNames.Length,
            ppEnabledLayerNames = vkLayerNames,
            enabledExtensionCount = vkInstanceExtensions.Length,
            ppEnabledExtensionNames = vkInstanceExtensions
        };

        VkDebugUtilsMessengerCreateInfoEXT debugUtilsCreateInfo = new();
        if (instanceLayers.Count > 0 && DebugUtils)
        {
            debugUtilsCreateInfo.messageSeverity = VkDebugUtilsMessageSeverityFlagsEXT.Error | VkDebugUtilsMessageSeverityFlagsEXT.Warning;
            debugUtilsCreateInfo.messageType = VkDebugUtilsMessageTypeFlagsEXT.Validation | VkDebugUtilsMessageTypeFlagsEXT.Performance;
            debugUtilsCreateInfo.pfnUserCallback = &DebugMessengerCallback;
            instanceCreateInfo.pNext = &debugUtilsCreateInfo;
        }

        VkResult result = vkCreateInstance(&instanceCreateInfo, out VkInstance);
        if (result != VK_SUCCESS)
        {
            throw new InvalidOperationException($"Failed to create vulkan instance: {result}");
        }

        InstanceApi = GetApi(VkInstance);

        if (instanceLayers.Count > 0 && DebugUtils)
        {
            InstanceApi.vkCreateDebugUtilsMessengerEXT(&debugUtilsCreateInfo, null, out _debugMessenger).CheckResult();
        }

        Log.Info($"Created VkInstance with version: {appInfo.apiVersion.Major}.{appInfo.apiVersion.Minor}.{appInfo.apiVersion.Patch}");

        VkSurfaceKHR surface = window.CreateSurface(VkInstance);

        uint physicalDevicesCount = 0;
        InstanceApi.vkEnumeratePhysicalDevices(&physicalDevicesCount, null).CheckResult();
        if (physicalDevicesCount == 0)
        {
            throw new Exception("Vulkan: Failed to find GPUs with Vulkan support");
        }

        Span<VkPhysicalDevice> physicalDevices = stackalloc VkPhysicalDevice[(int)physicalDevicesCount];
        InstanceApi.vkEnumeratePhysicalDevices(physicalDevices).CheckResult();

        for (int i = 0; i < physicalDevicesCount; i++)
        {
            VkPhysicalDevice physicalDevice = physicalDevices[i];
            if (!IsDeviceSuitable(physicalDevice, surface))
                continue;

            VkPhysicalDeviceVulkan13Features queryVulkan13Features = new();
            VkPhysicalDeviceFeatures2 queryDeviceFeatures2 = new()
            {
                pNext = &queryVulkan13Features
            };
            InstanceApi.vkGetPhysicalDeviceFeatures2(physicalDevice, &queryDeviceFeatures2);

            if (!queryVulkan13Features.dynamicRendering || !queryVulkan13Features.synchronization2)
                continue;

            InstanceApi.vkGetPhysicalDeviceProperties(physicalDevice, out VkPhysicalDeviceProperties checkProperties);
            bool discrete = checkProperties.deviceType == VkPhysicalDeviceType.DiscreteGpu;
            if (discrete || PhysicalDevice.IsNull)
            {
                PhysicalDevice = physicalDevice;
                if (discrete)
                    break;
            }
        }

        if (PhysicalDevice.IsNull)
        {
            throw new Exception("Vulkan: Failed to find a suitable GPU with Vulkan 1.3 dynamicRendering & synchronization2");
        }

        InstanceApi.vkGetPhysicalDeviceProperties(PhysicalDevice, out VkPhysicalDeviceProperties properties);
        string gpuName = Encoding.UTF8
            .GetString(properties.deviceName, (int)VK_MAX_PHYSICAL_DEVICE_NAME_SIZE)
            .TrimEnd('\0');
        Log.Info($"Selected GPU: {gpuName}");

        VkPhysicalDeviceFeatures2 supportedFeatures2 = new();
        InstanceApi.vkGetPhysicalDeviceFeatures2(PhysicalDevice, &supportedFeatures2);

        var queueFamilies = FindQueueFamilies(PhysicalDevice, surface);
        GraphicsQueueFamily = queueFamilies.graphicsFamily;

        HashSet<uint> uniqueQueueFamilies = [queueFamilies.graphicsFamily, queueFamilies.presentFamily];
        float priority = 1.0f;
        uint queueCount = 0;
        VkDeviceQueueCreateInfo* queueCreateInfos = stackalloc VkDeviceQueueCreateInfo[2];
        foreach (uint queueFamily in uniqueQueueFamilies)
        {
            queueCreateInfos[queueCount++] = new VkDeviceQueueCreateInfo
            {
                queueFamilyIndex = queueFamily,
                queueCount = 1,
                pQueuePriorities = &priority
            };
        }

        List<VkUtf8String> enabledExtensions =
        [
            VK_KHR_SWAPCHAIN_EXTENSION_NAME
        ];

        VkPhysicalDeviceVulkan13Features deviceFeatures13 = new()
        {
            synchronization2 = true,
            dynamicRendering = true
        };

        VkPhysicalDeviceFeatures2 enableDeviceFeatures2 = new()
        {
            pNext = &deviceFeatures13
        };
        enableDeviceFeatures2.features.samplerAnisotropy = supportedFeatures2.features.samplerAnisotropy;
        enableDeviceFeatures2.features.shaderStorageImageExtendedFormats = supportedFeatures2.features.shaderStorageImageExtendedFormats;

        using var deviceExtensionNames = new VkStringArray(enabledExtensions);
        VkDeviceCreateInfo deviceCreateInfo = new()
        {
            pNext = &enableDeviceFeatures2,
            queueCreateInfoCount = queueCount,
            pQueueCreateInfos = queueCreateInfos,
            enabledExtensionCount = deviceExtensionNames.Length,
            ppEnabledExtensionNames = deviceExtensionNames,
            pEnabledFeatures = null,
        };

        result = InstanceApi.vkCreateDevice(PhysicalDevice, &deviceCreateInfo, null, out VkDevice);
        if (result != VkResult.Success)
            throw new Exception($"Failed to create Vulkan Logical Device, {result}");

        DeviceApi = GetApi(VkInstance, VkDevice);
        DeviceApi.vkGetDeviceQueue(queueFamilies.graphicsFamily, 0, out GraphicsQueue);
        DeviceApi.vkGetDeviceQueue(queueFamilies.presentFamily, 0, out PresentQueue);

        VmaAllocatorCreateInfo allocatorCreateInfo = new()
        {
            flags = VmaAllocatorCreateFlags.KHRDedicatedAllocation | VmaAllocatorCreateFlags.KHRBindMemory2,
            instance = VkInstance,
            vulkanApiVersion = VkVersion.Version_1_3,
            physicalDevice = PhysicalDevice,
            device = VkDevice,
        };
        vmaCreateAllocator(in allocatorCreateInfo, out Allocator).CheckResult();

        Swapchain = new Swapchain(this, surface, window);
        Supports4xMsaa = QuerySupports4xMsaa(Swapchain.Format);

        _perFrame = new PerFrame[Swapchain.ImageCount];
        for (int i = 0; i < _perFrame.Length; i++)
        {
            DeviceApi.vkCreateFence(VkFenceCreateFlags.Signaled, out _perFrame[i].QueueSubmitFence).CheckResult();
            VkCommandPoolCreateInfo poolCreateInfo = new()
            {
                flags = VkCommandPoolCreateFlags.Transient,
                queueFamilyIndex = queueFamilies.graphicsFamily,
            };
            DeviceApi.vkCreateCommandPool(&poolCreateInfo, null, out _perFrame[i].PrimaryCommandPool).CheckResult();
            DeviceApi.vkAllocateCommandBuffer(_perFrame[i].PrimaryCommandPool, out _perFrame[i].PrimaryCommandBuffer).CheckResult();
        }

        // Global descriptor pool supporting UBOs, SSBOs, combined image samplers, and storage images
        VkDescriptorPoolSize* poolSizes = stackalloc VkDescriptorPoolSize[4]
        {
            new(VkDescriptorType.UniformBuffer, 256),
            new(VkDescriptorType.StorageBuffer, 128),
            new(VkDescriptorType.CombinedImageSampler, 512),
            new(VkDescriptorType.StorageImage, 256)
        };
        VkDescriptorPoolCreateInfo descriptorPoolInfo = new()
        {
            flags = VkDescriptorPoolCreateFlags.FreeDescriptorSet,
            maxSets = 512,
            poolSizeCount = 4,
            pPoolSizes = poolSizes
        };
        DeviceApi.vkCreateDescriptorPool(&descriptorPoolInfo, null, out DescriptorPool).CheckResult();

        LinearClampSampler = CreateSampler(VkFilter.Linear, VkSamplerAddressMode.ClampToEdge, 16.0f, false);
        LinearRepeatSampler = CreateSampler(VkFilter.Linear, VkSamplerAddressMode.Repeat, 16.0f, false);
        NearestClampSampler = CreateSampler(VkFilter.Nearest, VkSamplerAddressMode.ClampToEdge, 0.0f, false);
        ShadowCompareSampler = CreateSampler(VkFilter.Linear, VkSamplerAddressMode.ClampToEdge, 0.0f, true);
    }

    public VkSampler CreateSampler(VkFilter filter, VkSamplerAddressMode addressMode, float maxLod, bool compareEnable)
        => CreateSampler(filter, addressMode, maxLod, compareEnable, false, 1.0f);

    public VkSampler CreateSampler(VkFilter filter, VkSamplerAddressMode addressMode, float maxLod, bool compareEnable, bool anisotropyEnable, float maxAnisotropy)
    {
        VkSamplerCreateInfo samplerInfo = new()
        {
            magFilter = filter,
            minFilter = filter,
            mipmapMode = filter == VkFilter.Linear ? VkSamplerMipmapMode.Linear : VkSamplerMipmapMode.Nearest,
            addressModeU = addressMode,
            addressModeV = addressMode,
            addressModeW = addressMode,
            mipLodBias = 0.0f,
            anisotropyEnable = anisotropyEnable,
            maxAnisotropy = anisotropyEnable ? maxAnisotropy : 1.0f,
            compareEnable = compareEnable,
            compareOp = compareEnable ? VkCompareOp.LessOrEqual : VkCompareOp.Never,
            minLod = 0.0f,
            maxLod = maxLod,
            borderColor = VkBorderColor.FloatOpaqueWhite
        };
        DeviceApi.vkCreateSampler(&samplerInfo, null, out VkSampler sampler).CheckResult();
        return sampler;
    }

    public void RequestResize() => _resizeRequested = true;

    public void Dispose()
    {
        WaitIdle();

        DeviceApi.vkDestroySampler(LinearClampSampler);
        DeviceApi.vkDestroySampler(LinearRepeatSampler);
        DeviceApi.vkDestroySampler(NearestClampSampler);
        DeviceApi.vkDestroySampler(ShadowCompareSampler);
        DeviceApi.vkDestroyDescriptorPool(DescriptorPool);

        Swapchain.Dispose();

        for (var i = 0; i < _perFrame.Length; i++)
        {
            DeviceApi.vkDestroyFence(_perFrame[i].QueueSubmitFence);
            if (_perFrame[i].PrimaryCommandBuffer != IntPtr.Zero)
            {
                DeviceApi.vkFreeCommandBuffers(_perFrame[i].PrimaryCommandPool, _perFrame[i].PrimaryCommandBuffer);
                _perFrame[i].PrimaryCommandBuffer = IntPtr.Zero;
            }
            DeviceApi.vkDestroyCommandPool(_perFrame[i].PrimaryCommandPool);

            if (_perFrame[i].SwapchainAcquireSemaphore != VkSemaphore.Null)
            {
                DeviceApi.vkDestroySemaphore(_perFrame[i].SwapchainAcquireSemaphore);
            }
            if (_perFrame[i].SwapchainReleaseSemaphore != VkSemaphore.Null)
            {
                DeviceApi.vkDestroySemaphore(_perFrame[i].SwapchainReleaseSemaphore);
            }
        }

        foreach (VkSemaphore semaphore in _recycledSemaphores)
        {
            DeviceApi.vkDestroySemaphore(semaphore);
        }
        _recycledSemaphores.Clear();

        vmaDestroyAllocator(Allocator);

        if (VkDevice.IsNotNull)
            DeviceApi.vkDestroyDevice();
        if (_debugMessenger != VkDebugUtilsMessengerEXT.Null)
            InstanceApi.vkDestroyDebugUtilsMessengerEXT(_debugMessenger);
        if (VkInstance != VkInstance.Null)
            InstanceApi.vkDestroyInstance();
    }

    public void WaitIdle()
    {
        DeviceApi.vkDeviceWaitIdle().CheckResult();
    }

    public void RenderFrame(
        Action<VkCommandBuffer, VkImage, VkImageView, VkExtent2D, uint> draw,
        Action<uint, uint>? onResized = null)
    {
        if (_resizeRequested)
        {
            _resizeRequested = false;
            Swapchain.Recreate();
            onResized?.Invoke(Swapchain.Extent.width, Swapchain.Extent.height);
        }

        VkExtent2D pixelExtent = Swapchain.Window.PixelExtent;
        if (pixelExtent.width == 0 || pixelExtent.height == 0)
            return;

        VkResult result = AcquireNextImage(out _frameIndex);
        if (result == VkResult.SuboptimalKHR || result == VkResult.ErrorOutOfDateKHR)
        {
            Swapchain.Recreate();
            onResized?.Invoke(Swapchain.Extent.width, Swapchain.Extent.height);
            result = AcquireNextImage(out _frameIndex);
        }

        if (result != VkResult.Success)
        {
            DeviceApi.vkDeviceWaitIdle();
            return;
        }

        VkCommandBuffer commandBuffer = _perFrame[_frameIndex].PrimaryCommandBuffer;
        VkCommandBufferBeginInfo beginInfo = new()
        {
            flags = VkCommandBufferUsageFlags.OneTimeSubmit
        };
        DeviceApi.vkBeginCommandBuffer(commandBuffer, &beginInfo).CheckResult();

        draw(commandBuffer, Swapchain.Images[_frameIndex], Swapchain.ImageViews[_frameIndex], Swapchain.Extent, _frameIndex);

        DeviceApi.vkEndCommandBuffer(commandBuffer).CheckResult();

        if (_perFrame[_frameIndex].SwapchainReleaseSemaphore == VkSemaphore.Null)
        {
            DeviceApi.vkCreateSemaphore(out _perFrame[_frameIndex].SwapchainReleaseSemaphore).CheckResult();
        }

        VkPipelineStageFlags waitStage = VkPipelineStageFlags.ColorAttachmentOutput;
        VkSemaphore waitSemaphore = _perFrame[_frameIndex].SwapchainAcquireSemaphore;
        VkSemaphore signalSemaphore = _perFrame[_frameIndex].SwapchainReleaseSemaphore;

        VkSubmitInfo submitInfo = new()
        {
            commandBufferCount = 1u,
            pCommandBuffers = &commandBuffer,
            waitSemaphoreCount = 1u,
            pWaitSemaphores = &waitSemaphore,
            pWaitDstStageMask = &waitStage,
            signalSemaphoreCount = 1u,
            pSignalSemaphores = &signalSemaphore
        };

        DeviceApi.vkQueueSubmit(GraphicsQueue, submitInfo, _perFrame[_frameIndex].QueueSubmitFence).CheckResult();

        result = PresentImage(_frameIndex);
        if (result == VkResult.SuboptimalKHR || result == VkResult.ErrorOutOfDateKHR)
        {
            _resizeRequested = true;
        }
        else if (result != VkResult.Success)
        {
            Log.Error($"Failed to present swapchain image: {result}");
        }
    }

    public VkCommandBuffer BeginSingleTimeCommands()
    {
        VkCommandBufferAllocateInfo allocInfo = new()
        {
            commandPool = _perFrame[_frameIndex].PrimaryCommandPool,
            level = VkCommandBufferLevel.Primary,
            commandBufferCount = 1
        };
        VkCommandBuffer cmd;
        DeviceApi.vkAllocateCommandBuffers(&allocInfo, &cmd).CheckResult();

        VkCommandBufferBeginInfo beginInfo = new()
        {
            flags = VkCommandBufferUsageFlags.OneTimeSubmit
        };
        DeviceApi.vkBeginCommandBuffer(cmd, &beginInfo).CheckResult();
        return cmd;
    }

    public void EndSingleTimeCommands(VkCommandBuffer commandBuffer)
    {
        DeviceApi.vkEndCommandBuffer(commandBuffer).CheckResult();

        VkSubmitInfo submitInfo = new()
        {
            commandBufferCount = 1,
            pCommandBuffers = &commandBuffer
        };

        DeviceApi.vkCreateFence(out VkFence fence).CheckResult();
        DeviceApi.vkQueueSubmit(GraphicsQueue, 1, &submitInfo, fence).CheckResult();
        DeviceApi.vkWaitForFences(1, &fence, true, ulong.MaxValue).CheckResult();
        DeviceApi.vkDestroyFence(fence);
    }

    public VkResult CreateShaderModule(ReadOnlySpan<byte> data, out VkShaderModule module)
    {
        return DeviceApi.vkCreateShaderModule(data, null, out module);
    }

    public void TransitionImageLayout(
        VkCommandBuffer commandBuffer,
        VkImage image,
        VkImageLayout oldLayout,
        VkImageLayout newLayout,
        VkAccessFlags2 srcAccessMask,
        VkAccessFlags2 dstAccessMask,
        VkPipelineStageFlags2 srcStage,
        VkPipelineStageFlags2 dstStage,
        VkImageAspectFlags aspectMask = VkImageAspectFlags.Color,
        uint baseMipLevel = 0,
        uint levelCount = 1,
        uint baseArrayLayer = 0,
        uint layerCount = 1)
    {
        VkImageMemoryBarrier2 imageBarrier = new()
        {
            srcStageMask = srcStage,
            srcAccessMask = srcAccessMask,
            dstStageMask = dstStage,
            dstAccessMask = dstAccessMask,
            oldLayout = oldLayout,
            newLayout = newLayout,
            srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED,
            image = image,
            subresourceRange = new VkImageSubresourceRange(aspectMask, baseMipLevel, levelCount, baseArrayLayer, layerCount)
        };

        VkDependencyInfo dependencyInfo = new()
        {
            dependencyFlags = 0,
            imageMemoryBarrierCount = 1,
            pImageMemoryBarriers = &imageBarrier
        };

        DeviceApi.vkCmdPipelineBarrier2(commandBuffer, &dependencyInfo);
    }

    public void MemoryBarrier(
        VkCommandBuffer commandBuffer,
        VkAccessFlags2 srcAccessMask,
        VkAccessFlags2 dstAccessMask,
        VkPipelineStageFlags2 srcStage,
        VkPipelineStageFlags2 dstStage)
    {
        VkMemoryBarrier2 memoryBarrier = new()
        {
            srcStageMask = srcStage,
            srcAccessMask = srcAccessMask,
            dstStageMask = dstStage,
            dstAccessMask = dstAccessMask
        };

        VkDependencyInfo dependencyInfo = new()
        {
            dependencyFlags = 0,
            memoryBarrierCount = 1,
            pMemoryBarriers = &memoryBarrier
        };

        DeviceApi.vkCmdPipelineBarrier2(commandBuffer, &dependencyInfo);
    }

    private bool QuerySupports4xMsaa(VkFormat format)
    {
        VkResult result = InstanceApi.vkGetPhysicalDeviceImageFormatProperties(
            PhysicalDevice, format, VkImageType.Image2D, VkImageTiling.Optimal,
            VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.Sampled,
            VkImageCreateFlags.None, out VkImageFormatProperties properties);

        return result == VkResult.Success && (properties.sampleCounts & VkSampleCountFlags.Count4) != 0;
    }

    private VkResult AcquireNextImage(out uint imageIndex)
    {
        VkSemaphore acquireSemaphore;
        if (_recycledSemaphores.Count == 0)
        {
            DeviceApi.vkCreateSemaphore(out acquireSemaphore).CheckResult();
        }
        else
        {
            acquireSemaphore = _recycledSemaphores[^1];
            _recycledSemaphores.RemoveAt(_recycledSemaphores.Count - 1);
        }

        VkResult result = DeviceApi.vkAcquireNextImageKHR(Swapchain.Handle, ulong.MaxValue, acquireSemaphore, VkFence.Null, out imageIndex);
        if (result != VkResult.Success)
        {
            _recycledSemaphores.Add(acquireSemaphore);
            return result;
        }

        if (_perFrame[imageIndex].QueueSubmitFence != VkFence.Null)
        {
            DeviceApi.vkWaitForFences(_perFrame[imageIndex].QueueSubmitFence, true, ulong.MaxValue);
            DeviceApi.vkResetFences(_perFrame[imageIndex].QueueSubmitFence);
        }

        if (_perFrame[imageIndex].PrimaryCommandPool != VkCommandPool.Null)
        {
            DeviceApi.vkResetCommandPool(_perFrame[imageIndex].PrimaryCommandPool, VkCommandPoolResetFlags.None);
        }

        VkSemaphore oldSemaphore = _perFrame[imageIndex].SwapchainAcquireSemaphore;
        if (oldSemaphore != VkSemaphore.Null)
        {
            _recycledSemaphores.Add(oldSemaphore);
        }

        _perFrame[imageIndex].SwapchainAcquireSemaphore = acquireSemaphore;
        return VkResult.Success;
    }

    private VkResult PresentImage(uint imageIndex)
    {
        return DeviceApi.vkQueuePresentKHR(PresentQueue, _perFrame[imageIndex].SwapchainReleaseSemaphore, Swapchain.Handle, imageIndex);
    }

    private bool IsDeviceSuitable(VkPhysicalDevice physicalDevice, VkSurfaceKHR surface)
    {
        uint extCount = 0;
        InstanceApi.vkEnumerateDeviceExtensionProperties(physicalDevice, null, &extCount, null);
        if (extCount == 0)
            return false;

        VkExtensionProperties[] exts = new VkExtensionProperties[extCount];
        fixed (VkExtensionProperties* pExts = exts)
        {
            InstanceApi.vkEnumerateDeviceExtensionProperties(physicalDevice, null, &extCount, pExts);
        }

        bool hasSwapchain = false;
        for (int i = 0; i < extCount; i++)
        {
            fixed (byte* pName = exts[i].extensionName)
            {
                if (new VkUtf8String(pName) == VK_KHR_SWAPCHAIN_EXTENSION_NAME)
                {
                    hasSwapchain = true;
                    break;
                }
            }
        }
        if (!hasSwapchain)
            return false;

        uint qCount = 0;
        InstanceApi.vkGetPhysicalDeviceQueueFamilyProperties(physicalDevice, &qCount, null);
        Span<VkQueueFamilyProperties> queueFamilies = stackalloc VkQueueFamilyProperties[(int)qCount];
        InstanceApi.vkGetPhysicalDeviceQueueFamilyProperties(physicalDevice, queueFamilies);
        bool hasGraphics = false;
        bool hasPresent = false;
        for (uint i = 0; i < qCount; i++)
        {
            if ((queueFamilies[(int)i].queueFlags & (VkQueueFlags.Graphics | VkQueueFlags.Compute)) ==
                (VkQueueFlags.Graphics | VkQueueFlags.Compute))
            {
                hasGraphics = true;
            }
            InstanceApi.vkGetPhysicalDeviceSurfaceSupportKHR(physicalDevice, i, surface, out VkBool32 presentSupport);
            if (presentSupport)
            {
                hasPresent = true;
            }
        }
        return hasGraphics && hasPresent;
    }

    private (uint graphicsFamily, uint presentFamily) FindQueueFamilies(VkPhysicalDevice device, VkSurfaceKHR surface)
    {
        uint queueFamilyCount = 0;
        InstanceApi.vkGetPhysicalDeviceQueueFamilyProperties(device, &queueFamilyCount, null);
        Span<VkQueueFamilyProperties> queueFamilies = stackalloc VkQueueFamilyProperties[(int)queueFamilyCount];
        InstanceApi.vkGetPhysicalDeviceQueueFamilyProperties(device, queueFamilies);

        uint graphics = uint.MaxValue;
        uint present = uint.MaxValue;

        for (uint i = 0; i < queueFamilyCount; i++)
        {
            bool hasGraphicsAndCompute =
                (queueFamilies[(int)i].queueFlags & (VkQueueFlags.Graphics | VkQueueFlags.Compute)) ==
                (VkQueueFlags.Graphics | VkQueueFlags.Compute);
            if (hasGraphicsAndCompute)
                graphics = i;

            InstanceApi.vkGetPhysicalDeviceSurfaceSupportKHR(device, i, surface, out VkBool32 presentSupport);
            if (presentSupport)
                present = i;

            if (graphics != uint.MaxValue && present != uint.MaxValue)
                break;
        }

        if (graphics == uint.MaxValue || present == uint.MaxValue)
            throw new Exception("Vulkan: Required graphics+compute and present queue families not found.");

        return (graphics, present);
    }

    private static void GetOptimalValidationLayers(HashSet<VkUtf8String> availableLayers, List<VkUtf8String> instanceLayers)
    {
        VkUtf8String khronosValidation = "VK_LAYER_KHRONOS_validation"u8;
        if (availableLayers.Contains(khronosValidation))
        {
            instanceLayers.Add(khronosValidation);
        }
    }

    private static VkUtf8String[] EnumerateInstanceLayers()
    {
        if (vkInitialize() != VkResult.Success)
            return [];

        uint count = 0;
        if (vkEnumerateInstanceLayerProperties(&count, null) != VkResult.Success || count == 0)
            return [];

        VkLayerProperties[] props = new VkLayerProperties[(int)count];
        vkEnumerateInstanceLayerProperties(props).CheckResult();
        VkUtf8String[] result = new VkUtf8String[count];
        for (int i = 0; i < count; i++)
        {
            fixed (byte* pLayerName = props[i].layerName)
            {
                result[i] = new VkUtf8String(pLayerName);
            }
        }
        return result;
    }

    private static VkUtf8String[] GetInstanceExtensions()
    {
        if (vkInitialize() != VkResult.Success)
            return [];

        uint count = 0;
        if (vkEnumerateInstanceExtensionProperties(&count, null) != VkResult.Success || count == 0)
            return [];

        VkExtensionProperties[] props = new VkExtensionProperties[(int)count];
        vkEnumerateInstanceExtensionProperties(props);
        VkUtf8String[] extensions = new VkUtf8String[count];
        for (int i = 0; i < count; i++)
        {
            fixed (byte* pExtensionName = props[i].extensionName)
            {
                extensions[i] = new VkUtf8String(pExtensionName);
            }
        }
        return extensions;
    }

    [UnmanagedCallersOnly]
    private static uint DebugMessengerCallback(
        VkDebugUtilsMessageSeverityFlagsEXT messageSeverity,
        VkDebugUtilsMessageTypeFlagsEXT messageTypes,
        VkDebugUtilsMessengerCallbackDataEXT* pCallbackData,
        void* pUserData)
    {
        string? message = PtrToStringUTF8(pCallbackData->pMessage);
        if (messageSeverity >= VkDebugUtilsMessageSeverityFlagsEXT.Error)
            Log.Error($"[Vulkan] {message}");
        else
            Log.Warn($"[Vulkan] {message}");

        return VK_FALSE;
    }

    private struct PerFrame
    {
        public VkFence QueueSubmitFence;
        public VkCommandPool PrimaryCommandPool;
        public VkCommandBuffer PrimaryCommandBuffer;
        public VkSemaphore SwapchainAcquireSemaphore;
        public VkSemaphore SwapchainReleaseSemaphore;
    }
}
