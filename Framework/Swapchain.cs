// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using static Vortice.Vulkan.Vulkan;

namespace Vortice.Vulkan;

public sealed unsafe class Swapchain : IDisposable
{
    public readonly GraphicsDevice Device;
    public readonly Window Window;
    private VkImage[] _swapChainImages = [];
    private VkImageView[] _swapChainImageViews = [];
    private readonly VkSurfaceKHR _surface;
    public VkSwapchainKHR Handle;

    public int ImageCount => _swapChainImageViews.Length;
    public VkFormat Format { get; private set; }
    public VkExtent2D Extent { get; private set; }
    public VkImage[] Images => _swapChainImages;
    public VkImageView[] ImageViews => _swapChainImageViews;

    public Swapchain(GraphicsDevice device, VkSurfaceKHR surface, Window window)
    {
        Device = device;
        _surface = surface;
        Window = window;
        CreateOrRecreate();
    }

    public void Recreate()
    {
        VkExtent2D pixelExtent = Window.PixelExtent;
        if (pixelExtent.width == 0 || pixelExtent.height == 0)
            return;

        Device.WaitIdle();
        CreateOrRecreate();
    }

    private void CreateOrRecreate()
    {
        VkSwapchainKHR oldSwapchain = Handle;
        VkImageView[] oldImageViews = _swapChainImageViews;

        SwapChainSupportDetails swapChainSupport = Utils.QuerySwapChainSupport(Device.InstanceApi, Device.PhysicalDevice, _surface);
        VkSurfaceFormatKHR surfaceFormat = ChooseSwapSurfaceFormat(swapChainSupport.Formats);
        VkPresentModeKHR presentMode = ChooseSwapPresentMode(swapChainSupport.PresentModes);
        Extent = ChooseSwapExtent(swapChainSupport.Capabilities);

        uint imageCount = swapChainSupport.Capabilities.minImageCount + 1;
        if (swapChainSupport.Capabilities.maxImageCount > 0 &&
            imageCount > swapChainSupport.Capabilities.maxImageCount)
        {
            imageCount = swapChainSupport.Capabilities.maxImageCount;
        }

        VkSwapchainCreateInfoKHR createInfo = new()
        {
            surface = _surface,
            minImageCount = imageCount,
            imageFormat = surfaceFormat.format,
            imageColorSpace = surfaceFormat.colorSpace,
            imageExtent = Extent,
            imageArrayLayers = 1,
            imageUsage = VkImageUsageFlags.ColorAttachment | VkImageUsageFlags.TransferDst,
            imageSharingMode = VkSharingMode.Exclusive,
            preTransform = swapChainSupport.Capabilities.currentTransform,
            compositeAlpha = VkCompositeAlphaFlagsKHR.Opaque,
            presentMode = presentMode,
            clipped = true,
            oldSwapchain = oldSwapchain
        };

        Device.DeviceApi.vkCreateSwapchainKHR(&createInfo, null, out Handle).CheckResult();

        for (int i = 0; i < oldImageViews.Length; i++)
        {
            Device.DeviceApi.vkDestroyImageView(oldImageViews[i]);
        }
        if (oldSwapchain != VkSwapchainKHR.Null)
        {
            Device.DeviceApi.vkDestroySwapchainKHR(oldSwapchain);
        }

        Device.DeviceApi.vkGetSwapchainImagesKHR(Handle, out uint swapChainImageCount).CheckResult();
        Span<VkImage> swapChainImages = stackalloc VkImage[(int)swapChainImageCount];
        Device.DeviceApi.vkGetSwapchainImagesKHR(Handle, swapChainImages).CheckResult();
        _swapChainImages = swapChainImages.ToArray();
        _swapChainImageViews = new VkImageView[swapChainImageCount];

        Format = createInfo.imageFormat;

        for (int i = 0; i < swapChainImageCount; i++)
        {
            var viewCreateInfo = new VkImageViewCreateInfo(
                _swapChainImages[i],
                VkImageViewType.Image2D,
                surfaceFormat.format,
                VkComponentMapping.Rgba,
                new VkImageSubresourceRange(VkImageAspectFlags.Color, 0, 1, 0, 1)
            );
            Device.DeviceApi.vkCreateImageView(&viewCreateInfo, null, out _swapChainImageViews[i]).CheckResult();
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < _swapChainImageViews.Length; i++)
        {
            Device.DeviceApi.vkDestroyImageView(_swapChainImageViews[i]);
        }
        _swapChainImageViews = [];

        if (Handle != VkSwapchainKHR.Null)
        {
            Device.DeviceApi.vkDestroySwapchainKHR(Handle);
            Handle = VkSwapchainKHR.Null;
        }

        if (_surface != VkSurfaceKHR.Null)
        {
            Device.InstanceApi.vkDestroySurfaceKHR(_surface);
        }
    }

    private VkExtent2D ChooseSwapExtent(VkSurfaceCapabilitiesKHR capabilities)
    {
        if (capabilities.currentExtent.width != uint.MaxValue && capabilities.currentExtent.width > 0)
        {
            return capabilities.currentExtent;
        }

        VkExtent2D actualExtent = Window.PixelExtent;
        actualExtent = new VkExtent2D(
            Math.Clamp(actualExtent.width, capabilities.minImageExtent.width, capabilities.maxImageExtent.width),
            Math.Clamp(actualExtent.height, capabilities.minImageExtent.height, capabilities.maxImageExtent.height)
        );
        return actualExtent;
    }

    private static VkSurfaceFormatKHR ChooseSwapSurfaceFormat(ReadOnlySpan<VkSurfaceFormatKHR> availableFormats)
    {
        if ((availableFormats.Length == 1) && (availableFormats[0].format == VkFormat.Undefined))
        {
            return new VkSurfaceFormatKHR(VkFormat.B8G8R8A8Unorm, availableFormats[0].colorSpace);
        }

        // Prefer UNORM swapchain so our tonemap + sRGB + Jimenez 8-bit dither shader
        // writes exact sRGB-encoded values directly without double gamma.
        foreach (VkSurfaceFormatKHR availableFormat in availableFormats)
        {
            if (availableFormat.format == VkFormat.B8G8R8A8Unorm || availableFormat.format == VkFormat.R8G8B8A8Unorm)
            {
                return availableFormat;
            }
        }

        return availableFormats[0];
    }

    private static VkPresentModeKHR ChooseSwapPresentMode(ReadOnlySpan<VkPresentModeKHR> availablePresentModes)
    {
        foreach (VkPresentModeKHR availablePresentMode in availablePresentModes)
        {
            if (availablePresentMode == VkPresentModeKHR.Mailbox)
            {
                return availablePresentMode;
            }
        }

        return VkPresentModeKHR.Fifo;
    }
}
