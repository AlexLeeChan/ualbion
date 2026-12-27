using System;
using System.Runtime.InteropServices;
using Veldrid;

namespace UAlbion.Core.Veldrid.Textures;

static class CardMemory
{
    const long Unknown = 2L << 30; // Rather too little than too much
    const int HeapCountOffset = 4 + 32 * 8; // VkPhysicalDeviceMemoryProperties: the number of types, 32 of them, the number of heaps, 16 of them
    const int HeapSize = 16;
    const uint IsOnCard = 1;

    [DllImport("vulkan-1", EntryPoint = "vkGetPhysicalDeviceMemoryProperties"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern unsafe void GetMemory(IntPtr card, byte* result);

    /// <summary>In bytes</summary>
    public static unsafe long Read(GraphicsDevice device)
    {
        try
        {
            if (!device.GetVulkanInfo(out var info))
                return Unknown;

            var bytes = stackalloc byte[1024];
            GetMemory(info.PhysicalDevice, bytes);
            long most = 0;
            for (int i = 0; i < Math.Min(16, *(int*)(bytes + HeapCountOffset)); i++)
            {
                var heap = bytes + HeapCountOffset + 4 + i * HeapSize;
                if ((*(uint*)(heap + 8) & IsOnCard) != 0)
                    most = Math.Max(most, *(long*)heap);
            }

            return most > 0 ? most : Unknown;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return Unknown; }
    }
}
