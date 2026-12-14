// Copyright (c) Amer Koleci and Contributors.
// Licensed under the MIT License (MIT). See LICENSE in the repository root for more information.

using System.Runtime.CompilerServices;
using static Vortice.Vulkan.Vulkan;
using static Vortice.Vulkan.Vma;

namespace Vortice.Vulkan;

public sealed unsafe class VulkanBuffer : IDisposable
{
    private readonly GraphicsDevice _device;
    public readonly uint ByteSize;
    public readonly VkBuffer Handle;
    private readonly VmaAllocation _allocation;
    private readonly void* _mappedPtr;

    public VulkanBuffer(GraphicsDevice device, uint byteSize, VkBufferUsageFlags usage, bool cpuAccessible, bool hostRandom = false)
    {
        _device = device;
        ByteSize = byteSize;

        if (byteSize == 0)
            return;

        VkBufferCreateInfo bufferInfo = new()
        {
            size = byteSize,
            usage = usage,
            sharingMode = VkSharingMode.Exclusive
        };

        VmaAllocationCreateInfo allocationCreateInfo = new()
        {
            usage = VmaMemoryUsage.Auto
        };

        if (cpuAccessible)
        {
            allocationCreateInfo.flags = (hostRandom ? VmaAllocationCreateFlags.HostAccessRandom : VmaAllocationCreateFlags.HostAccessSequentialWrite) |
                                         VmaAllocationCreateFlags.Mapped;
        }

        VmaAllocationInfo allocInfo = default;
        vmaCreateBuffer(device.Allocator, in bufferInfo, in allocationCreateInfo, out Handle, out _allocation, &allocInfo).CheckResult();
        _mappedPtr = allocInfo.pMappedData;
    }

    public void* MappedPtr => _mappedPtr;

    public void Write<T>(in T data) where T : unmanaged
    {
        if (_mappedPtr != null)
        {
            Unsafe.CopyBlockUnaligned(_mappedPtr, Unsafe.AsPointer(ref Unsafe.AsRef(in data)), (uint)sizeof(T));
        }
        else
        {
            void* mapped;
            vmaMapMemory(_device.Allocator, _allocation, &mapped).CheckResult();
            Unsafe.CopyBlockUnaligned(mapped, Unsafe.AsPointer(ref Unsafe.AsRef(in data)), (uint)sizeof(T));
            vmaUnmapMemory(_device.Allocator, _allocation);
        }
    }

    public T Read<T>(uint byteOffset = 0) where T : unmanaged
    {
        T value = default;
        if (_mappedPtr != null)
        {
            Unsafe.CopyBlockUnaligned(&value, (byte*)_mappedPtr + byteOffset, (uint)sizeof(T));
        }
        else
        {
            void* mapped;
            vmaMapMemory(_device.Allocator, _allocation, &mapped).CheckResult();
            Unsafe.CopyBlockUnaligned(&value, (byte*)mapped + byteOffset, (uint)sizeof(T));
            vmaUnmapMemory(_device.Allocator, _allocation);
        }
        return value;
    }

    public void WriteSpan<T>(ReadOnlySpan<T> data, uint byteOffset = 0) where T : unmanaged
    {
        uint bytes = (uint)(data.Length * sizeof(T));
        fixed (T* src = data)
        {
            if (_mappedPtr != null)
            {
                Buffer.MemoryCopy(src, (byte*)_mappedPtr + byteOffset, ByteSize - byteOffset, bytes);
            }
            else
            {
                void* mapped;
                vmaMapMemory(_device.Allocator, _allocation, &mapped).CheckResult();
                Buffer.MemoryCopy(src, (byte*)mapped + byteOffset, ByteSize - byteOffset, bytes);
                vmaUnmapMemory(_device.Allocator, _allocation);
            }
        }
    }

    public static VulkanBuffer CreateDeviceLocal<T>(GraphicsDevice device, ReadOnlySpan<T> data, VkBufferUsageFlags usage) where T : unmanaged
    {
        uint byteSize = (uint)(data.Length * sizeof(T));
        using var staging = new VulkanBuffer(device, byteSize, VkBufferUsageFlags.TransferSrc, true);
        staging.WriteSpan(data);

        var gpuBuffer = new VulkanBuffer(device, byteSize, usage | VkBufferUsageFlags.TransferDst, false);

        VkCommandBuffer cmd = device.BeginSingleTimeCommands();
        VkBufferCopy copyRegion = new() { size = byteSize };
        device.DeviceApi.vkCmdCopyBuffer(cmd, staging.Handle, gpuBuffer.Handle, 1, &copyRegion);
        device.EndSingleTimeCommands(cmd);

        return gpuBuffer;
    }

    public void Dispose()
    {
        if (Handle != VkBuffer.Null)
        {
            vmaDestroyBuffer(_device.Allocator, Handle, _allocation);
        }
    }
}
