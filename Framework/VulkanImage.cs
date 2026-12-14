// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using static Vortice.Vulkan.Vulkan;
using static Vortice.Vulkan.Vma;

namespace Vortice.Vulkan;

public sealed unsafe class VulkanImage : IDisposable
{
    private readonly GraphicsDevice _device;
    public readonly VkImage Handle;
    private readonly VmaAllocation _allocation;
    public readonly VkImageView View;
    public readonly VkFormat Format;
    public readonly uint Width;
    public readonly uint Height;
    public readonly uint Depth;
    public readonly uint MipLevels;
    public readonly uint ArrayLayers;
    public readonly VkImageAspectFlags AspectMask;

    private readonly List<VkImageView> _extraViews = [];

    public VulkanImage(
        GraphicsDevice device,
        uint width,
        uint height,
        uint depth,
        VkFormat format,
        VkImageUsageFlags usage,
        VkImageType imageType = VkImageType.Image2D,
        VkImageViewType viewType = VkImageViewType.Image2D,
        uint mipLevels = 1,
        uint arrayLayers = 1,
        VkImageCreateFlags flags = VkImageCreateFlags.None,
        VkImageAspectFlags aspectMask = VkImageAspectFlags.Color,
        VkSampleCountFlags samples = VkSampleCountFlags.Count1)
    {
        _device = device;
        Width = width;
        Height = height;
        Depth = depth;
        Format = format;
        MipLevels = mipLevels;
        ArrayLayers = arrayLayers;
        AspectMask = aspectMask;

        VkImageCreateInfo imageInfo = new()
        {
            flags = flags,
            imageType = imageType,
            format = format,
            extent = new VkExtent3D(width, height, depth),
            mipLevels = mipLevels,
            arrayLayers = arrayLayers,
            samples = samples,
            tiling = VkImageTiling.Optimal,
            usage = usage,
            sharingMode = VkSharingMode.Exclusive,
            initialLayout = VkImageLayout.Undefined
        };

        VmaAllocationCreateInfo allocInfo = new()
        {
            usage = VmaMemoryUsage.Auto
        };

        vmaCreateImage(device.Allocator, in imageInfo, in allocInfo, out Handle, out _allocation).CheckResult();

        VkImageViewCreateInfo viewInfo = new()
        {
            image = Handle,
            viewType = viewType,
            format = format,
            components = VkComponentMapping.Rgba,
            subresourceRange = new VkImageSubresourceRange(aspectMask, 0, mipLevels, 0, arrayLayers)
        };
        device.DeviceApi.vkCreateImageView(&viewInfo, null, out View).CheckResult();
    }

    public VkImageView CreateSubView(VkImageViewType viewType, uint baseMip, uint mipCount, uint baseLayer, uint layerCount)
    {
        VkImageViewCreateInfo viewInfo = new()
        {
            image = Handle,
            viewType = viewType,
            format = Format,
            components = VkComponentMapping.Rgba,
            subresourceRange = new VkImageSubresourceRange(AspectMask, baseMip, mipCount, baseLayer, layerCount)
        };
        _device.DeviceApi.vkCreateImageView(&viewInfo, null, out VkImageView subView).CheckResult();
        _extraViews.Add(subView);
        return subView;
    }

    public void UploadData<T>(ReadOnlySpan<T> pixels, VkImageLayout finalLayout = VkImageLayout.ShaderReadOnlyOptimal) where T : unmanaged
    {
        uint byteSize = (uint)(pixels.Length * sizeof(T));
        using var staging = new VulkanBuffer(_device, byteSize, VkBufferUsageFlags.TransferSrc, true);
        staging.WriteSpan(pixels);

        VkCommandBuffer cmd = _device.BeginSingleTimeCommands();
        _device.TransitionImageLayout(
            cmd, Handle,
            VkImageLayout.Undefined, VkImageLayout.TransferDstOptimal,
            0, VkAccessFlags2.TransferWrite,
            VkPipelineStageFlags2.TopOfPipe, VkPipelineStageFlags2.Transfer,
            AspectMask, 0, MipLevels, 0, ArrayLayers);

        VkBufferImageCopy region = new()
        {
            bufferOffset = 0,
            bufferRowLength = 0,
            bufferImageHeight = 0,
            imageSubresource = new VkImageSubresourceLayers(AspectMask, 0, 0, ArrayLayers),
            imageOffset = VkOffset3D.Zero,
            imageExtent = new VkExtent3D(Width, Height, Depth)
        };

        _device.DeviceApi.vkCmdCopyBufferToImage(cmd, staging.Handle, Handle, VkImageLayout.TransferDstOptimal, 1, &region);

        _device.TransitionImageLayout(
            cmd, Handle,
            VkImageLayout.TransferDstOptimal, finalLayout,
            VkAccessFlags2.TransferWrite, VkAccessFlags2.ShaderRead,
            VkPipelineStageFlags2.Transfer, VkPipelineStageFlags2.AllCommands,
            AspectMask, 0, MipLevels, 0, ArrayLayers);

        _device.EndSingleTimeCommands(cmd);
    }

    public void Dispose()
    {
        foreach (VkImageView sub in _extraViews)
        {
            _device.DeviceApi.vkDestroyImageView(sub);
        }
        _extraViews.Clear();

        if (View != VkImageView.Null)
            _device.DeviceApi.vkDestroyImageView(View);
        if (Handle != VkImage.Null)
            vmaDestroyImage(_device.Allocator, Handle, _allocation);
    }
}
