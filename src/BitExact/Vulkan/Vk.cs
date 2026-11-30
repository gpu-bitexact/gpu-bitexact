using System.Runtime.InteropServices;

namespace BitExact.Vulkan;

// Minimal hand-written Vulkan 1.x bindings: only what a headless compute
// harness needs. No third-party dependency; the loader (vulkan-1.dll /
// libvulkan.so.1) exports every core entry point used here.
//
// Handles: dispatchable handles are pointers (nint); non-dispatchable handles
// are 64-bit integers (ulong). Struct layouts follow the C headers with
// natural alignment on 64-bit targets.

#pragma warning disable CS0649, IDE1006

[StructLayout(LayoutKind.Sequential)]
public struct VkApplicationInfo
{
    public uint sType; public nint pNext; public nint pApplicationName; public uint applicationVersion;
    public nint pEngineName; public uint engineVersion; public uint apiVersion;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkInstanceCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public nint pApplicationInfo;
    public uint enabledLayerCount; public nint ppEnabledLayerNames;
    public uint enabledExtensionCount; public nint ppEnabledExtensionNames;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDeviceQueueCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint queueFamilyIndex;
    public uint queueCount; public nint pQueuePriorities;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDeviceCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint queueCreateInfoCount;
    public nint pQueueCreateInfos; public uint enabledLayerCount; public nint ppEnabledLayerNames;
    public uint enabledExtensionCount; public nint ppEnabledExtensionNames; public nint pEnabledFeatures;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkQueueFamilyProperties
{
    public uint queueFlags; public uint queueCount; public uint timestampValidBits;
    public uint granW, granH, granD;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkBufferCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public ulong size; public uint usage;
    public uint sharingMode; public uint queueFamilyIndexCount; public nint pQueueFamilyIndices;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkMemoryRequirements { public ulong size; public ulong alignment; public uint memoryTypeBits; }

[StructLayout(LayoutKind.Sequential)]
public struct VkMemoryAllocateInfo { public uint sType; public nint pNext; public ulong allocationSize; public uint memoryTypeIndex; }

[StructLayout(LayoutKind.Sequential)]
public struct VkShaderModuleCreateInfo { public uint sType; public nint pNext; public uint flags; public nuint codeSize; public nint pCode; }

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorSetLayoutBinding
{
    public uint binding; public uint descriptorType; public uint descriptorCount; public uint stageFlags; public nint pImmutableSamplers;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorSetLayoutCreateInfo { public uint sType; public nint pNext; public uint flags; public uint bindingCount; public nint pBindings; }

[StructLayout(LayoutKind.Sequential)]
public struct VkPushConstantRange { public uint stageFlags; public uint offset; public uint size; }

[StructLayout(LayoutKind.Sequential)]
public struct VkPipelineLayoutCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint setLayoutCount; public nint pSetLayouts;
    public uint pushConstantRangeCount; public nint pPushConstantRanges;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkPipelineShaderStageCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint stage; public ulong module;
    public nint pName; public nint pSpecializationInfo;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkComputePipelineCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public VkPipelineShaderStageCreateInfo stage;
    public ulong layout; public ulong basePipelineHandle; public int basePipelineIndex;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorPoolSize { public uint type; public uint descriptorCount; }

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorPoolCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint maxSets; public uint poolSizeCount; public nint pPoolSizes;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorSetAllocateInfo
{
    public uint sType; public nint pNext; public ulong descriptorPool; public uint descriptorSetCount; public nint pSetLayouts;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkDescriptorBufferInfo { public ulong buffer; public ulong offset; public ulong range; }

[StructLayout(LayoutKind.Sequential)]
public struct VkWriteDescriptorSet
{
    public uint sType; public nint pNext; public ulong dstSet; public uint dstBinding; public uint dstArrayElement;
    public uint descriptorCount; public uint descriptorType; public nint pImageInfo; public nint pBufferInfo; public nint pTexelBufferView;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkCommandPoolCreateInfo { public uint sType; public nint pNext; public uint flags; public uint queueFamilyIndex; }

[StructLayout(LayoutKind.Sequential)]
public struct VkCommandBufferAllocateInfo
{
    public uint sType; public nint pNext; public ulong commandPool; public uint level; public uint commandBufferCount;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkCommandBufferBeginInfo { public uint sType; public nint pNext; public uint flags; public nint pInheritanceInfo; }

[StructLayout(LayoutKind.Sequential)]
public struct VkSubmitInfo
{
    public uint sType; public nint pNext; public uint waitSemaphoreCount; public nint pWaitSemaphores; public nint pWaitDstStageMask;
    public uint commandBufferCount; public nint pCommandBuffers; public uint signalSemaphoreCount; public nint pSignalSemaphores;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkMemoryBarrier { public uint sType; public nint pNext; public uint srcAccessMask; public uint dstAccessMask; }

[StructLayout(LayoutKind.Sequential)]
public struct VkQueryPoolCreateInfo
{
    public uint sType; public nint pNext; public uint flags; public uint queryType; public uint queryCount; public uint pipelineStatistics;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkFenceCreateInfo { public uint sType; public nint pNext; public uint flags; }

[StructLayout(LayoutKind.Sequential)]
public struct VkSemaphoreCreateInfo { public uint sType; public nint pNext; public uint flags; }

[StructLayout(LayoutKind.Sequential)]
public struct VkSemaphoreTypeCreateInfo { public uint sType; public nint pNext; public uint semaphoreType; public ulong initialValue; }

[StructLayout(LayoutKind.Sequential)]
public struct VkTimelineSemaphoreSubmitInfo
{
    public uint sType; public nint pNext; public uint waitSemaphoreValueCount; public nint pWaitSemaphoreValues;
    public uint signalSemaphoreValueCount; public nint pSignalSemaphoreValues;
}

[StructLayout(LayoutKind.Sequential)]
public struct VkSemaphoreWaitInfo { public uint sType; public nint pNext; public uint flags; public uint semaphoreCount; public nint pSemaphores; public nint pValues; }

[StructLayout(LayoutKind.Sequential)]
public struct VkSemaphoreSignalInfo { public uint sType; public nint pNext; public ulong semaphore; public ulong value; }

[StructLayout(LayoutKind.Sequential)]
public struct VkBufferCopy { public ulong srcOffset; public ulong dstOffset; public ulong size; }

public static unsafe class Vk
{
    const string Lib = "vulkan-1";

    public const uint SUCCESS = 0;
    public const uint ST_APPLICATION_INFO = 0, ST_INSTANCE_CREATE_INFO = 1, ST_DEVICE_QUEUE_CREATE_INFO = 2,
        ST_DEVICE_CREATE_INFO = 3, ST_SUBMIT_INFO = 4, ST_MEMORY_ALLOCATE_INFO = 5, ST_QUERY_POOL_CREATE_INFO = 11,
        ST_BUFFER_CREATE_INFO = 12, ST_SHADER_MODULE_CREATE_INFO = 16, ST_PIPELINE_SHADER_STAGE_CREATE_INFO = 18,
        ST_COMPUTE_PIPELINE_CREATE_INFO = 29, ST_PIPELINE_LAYOUT_CREATE_INFO = 30,
        ST_DESCRIPTOR_SET_LAYOUT_CREATE_INFO = 32, ST_DESCRIPTOR_POOL_CREATE_INFO = 33,
        ST_DESCRIPTOR_SET_ALLOCATE_INFO = 34, ST_WRITE_DESCRIPTOR_SET = 35, ST_COMMAND_POOL_CREATE_INFO = 39,
        ST_COMMAND_BUFFER_ALLOCATE_INFO = 40, ST_COMMAND_BUFFER_BEGIN_INFO = 42, ST_MEMORY_BARRIER = 46,
        ST_PHYSICAL_DEVICE_VULKAN_1_1_PROPERTIES = 50, ST_PHYSICAL_DEVICE_VULKAN_1_2_PROPERTIES = 52,
        ST_PHYSICAL_DEVICE_PROPERTIES_2 = 1000059001,
        ST_PHYSICAL_DEVICE_FEATURES_2 = 1000059000, ST_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES = 51,
        ST_PHYSICAL_DEVICE_SHADER_FMA_FEATURES_KHR = 1000579000,
        ST_FENCE_CREATE_INFO = 8, ST_SEMAPHORE_CREATE_INFO = 9, ST_SEMAPHORE_TYPE_CREATE_INFO = 1000207002,
        ST_TIMELINE_SEMAPHORE_SUBMIT_INFO = 1000207003, ST_SEMAPHORE_WAIT_INFO = 1000207004, ST_SEMAPHORE_SIGNAL_INFO = 1000207005;

    public const uint QUEUE_GRAPHICS_BIT = 0x1, QUEUE_COMPUTE_BIT = 0x2, QUEUE_TRANSFER_BIT = 0x4;
    public const uint SHARING_CONCURRENT = 1, SEMAPHORE_TYPE_TIMELINE = 1;
    public const uint BUFFER_USAGE_TRANSFER_SRC = 0x1, BUFFER_USAGE_TRANSFER_DST = 0x2;
    public const uint STAGE_TRANSFER = 0x1000, STAGE_ALL_COMMANDS = 0x10000;
    public const uint ACCESS_TRANSFER_READ = 0x800, ACCESS_TRANSFER_WRITE = 0x1000;
    public const uint MEM_DEVICE_LOCAL = 0x1, MEM_HOST_VISIBLE = 0x2, MEM_HOST_COHERENT = 0x4, MEM_HOST_CACHED = 0x8;
    public const uint BUFFER_USAGE_STORAGE = 0x20, BUFFER_USAGE_INDIRECT = 0x100;
    public const uint DESCRIPTOR_TYPE_STORAGE_BUFFER = 7;
    public const uint SHADER_STAGE_COMPUTE = 0x20;
    public const uint PIPELINE_BIND_POINT_COMPUTE = 1;
    public const uint CMD_POOL_RESET_COMMAND_BUFFER = 0x2;
    public const uint CMD_BUFFER_USAGE_ONE_TIME_SUBMIT = 0x1;
    public const uint QUERY_TYPE_TIMESTAMP = 2;
    public const uint QUERY_RESULT_64 = 0x1, QUERY_RESULT_WAIT = 0x2;
    public const uint STAGE_DRAW_INDIRECT = 0x2, STAGE_TOP_OF_PIPE = 0x1, STAGE_COMPUTE_SHADER = 0x800, STAGE_BOTTOM_OF_PIPE = 0x2000, STAGE_HOST = 0x4000;
    public const uint ACCESS_INDIRECT_COMMAND_READ = 0x1, ACCESS_SHADER_READ = 0x20, ACCESS_SHADER_WRITE = 0x40, ACCESS_HOST_READ = 0x2000, ACCESS_HOST_WRITE = 0x4000;

    public static uint MakeVersion(uint major, uint minor, uint patch = 0) => (major << 22) | (minor << 12) | patch;
    public static string VersionString(uint v) => $"{v >> 22}.{(v >> 12) & 0x3FF}.{v & 0xFFF}";

    public static void Check(int result, string what)
    {
        if (result != 0) throw new InvalidOperationException($"{what} failed: VkResult {result}");
    }

    [DllImport(Lib)] public static extern int vkCreateInstance(VkInstanceCreateInfo* info, nint alloc, nint* instance);
    [DllImport(Lib)] public static extern nint vkGetDeviceProcAddr(nint device, nint name);
    [DllImport(Lib)] public static extern void vkDestroyInstance(nint instance, nint alloc);
    [DllImport(Lib)] public static extern int vkEnumeratePhysicalDevices(nint instance, uint* count, nint* devices);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceProperties(nint pd, byte* props);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceProperties2(nint pd, byte* props2);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceFeatures2(nint pd, byte* features2);
    [DllImport(Lib)] public static extern int vkEnumerateDeviceExtensionProperties(nint pd, nint layer, uint* count, byte* props);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceQueueFamilyProperties(nint pd, uint* count, VkQueueFamilyProperties* props);
    [DllImport(Lib)] public static extern void vkGetPhysicalDeviceMemoryProperties(nint pd, byte* props);
    [DllImport(Lib)] public static extern int vkCreateDevice(nint pd, VkDeviceCreateInfo* info, nint alloc, nint* device);
    [DllImport(Lib)] public static extern void vkDestroyDevice(nint device, nint alloc);
    [DllImport(Lib)] public static extern void vkGetDeviceQueue(nint device, uint family, uint index, nint* queue);
    [DllImport(Lib)] public static extern int vkDeviceWaitIdle(nint device);

    [DllImport(Lib)] public static extern int vkCreateBuffer(nint device, VkBufferCreateInfo* info, nint alloc, ulong* buffer);
    [DllImport(Lib)] public static extern void vkDestroyBuffer(nint device, ulong buffer, nint alloc);
    [DllImport(Lib)] public static extern void vkGetBufferMemoryRequirements(nint device, ulong buffer, VkMemoryRequirements* req);
    [DllImport(Lib)] public static extern int vkAllocateMemory(nint device, VkMemoryAllocateInfo* info, nint alloc, ulong* memory);
    [DllImport(Lib)] public static extern void vkFreeMemory(nint device, ulong memory, nint alloc);
    [DllImport(Lib)] public static extern int vkBindBufferMemory(nint device, ulong buffer, ulong memory, ulong offset);
    [DllImport(Lib)] public static extern int vkMapMemory(nint device, ulong memory, ulong offset, ulong size, uint flags, void** data);
    [DllImport(Lib)] public static extern void vkUnmapMemory(nint device, ulong memory);

    [DllImport(Lib)] public static extern int vkCreateShaderModule(nint device, VkShaderModuleCreateInfo* info, nint alloc, ulong* module);
    [DllImport(Lib)] public static extern void vkDestroyShaderModule(nint device, ulong module, nint alloc);
    [DllImport(Lib)] public static extern int vkCreateDescriptorSetLayout(nint device, VkDescriptorSetLayoutCreateInfo* info, nint alloc, ulong* layout);
    [DllImport(Lib)] public static extern void vkDestroyDescriptorSetLayout(nint device, ulong layout, nint alloc);
    [DllImport(Lib)] public static extern int vkCreatePipelineLayout(nint device, VkPipelineLayoutCreateInfo* info, nint alloc, ulong* layout);
    [DllImport(Lib)] public static extern void vkDestroyPipelineLayout(nint device, ulong layout, nint alloc);
    [DllImport(Lib)] public static extern int vkCreateComputePipelines(nint device, ulong cache, uint count, VkComputePipelineCreateInfo* infos, nint alloc, ulong* pipelines);
    [DllImport(Lib)] public static extern void vkDestroyPipeline(nint device, ulong pipeline, nint alloc);
    [DllImport(Lib)] public static extern int vkCreateDescriptorPool(nint device, VkDescriptorPoolCreateInfo* info, nint alloc, ulong* pool);
    [DllImport(Lib)] public static extern void vkDestroyDescriptorPool(nint device, ulong pool, nint alloc);
    [DllImport(Lib)] public static extern int vkResetDescriptorPool(nint device, ulong pool, uint flags);
    [DllImport(Lib)] public static extern int vkAllocateDescriptorSets(nint device, VkDescriptorSetAllocateInfo* info, ulong* sets);
    [DllImport(Lib)] public static extern void vkUpdateDescriptorSets(nint device, uint writeCount, VkWriteDescriptorSet* writes, uint copyCount, nint copies);

    [DllImport(Lib)] public static extern int vkCreateCommandPool(nint device, VkCommandPoolCreateInfo* info, nint alloc, ulong* pool);
    [DllImport(Lib)] public static extern void vkDestroyCommandPool(nint device, ulong pool, nint alloc);
    [DllImport(Lib)] public static extern int vkAllocateCommandBuffers(nint device, VkCommandBufferAllocateInfo* info, nint* buffers);
    [DllImport(Lib)] public static extern int vkResetCommandBuffer(nint cmd, uint flags);
    [DllImport(Lib)] public static extern int vkBeginCommandBuffer(nint cmd, VkCommandBufferBeginInfo* info);
    [DllImport(Lib)] public static extern int vkEndCommandBuffer(nint cmd);
    [DllImport(Lib)] public static extern void vkCmdBindPipeline(nint cmd, uint bindPoint, ulong pipeline);
    [DllImport(Lib)] public static extern void vkCmdBindDescriptorSets(nint cmd, uint bindPoint, ulong layout, uint firstSet, uint count, ulong* sets, uint dynCount, uint* dynOffsets);
    [DllImport(Lib)] public static extern void vkCmdPushConstants(nint cmd, ulong layout, uint stages, uint offset, uint size, void* values);
    [DllImport(Lib)] public static extern void vkCmdDispatch(nint cmd, uint x, uint y, uint z);
    [DllImport(Lib)] public static extern void vkCmdDispatchIndirect(nint cmd, ulong buffer, ulong offset);
    [DllImport(Lib)] public static extern void vkCmdPipelineBarrier(nint cmd, uint srcStage, uint dstStage, uint depFlags, uint memCount, VkMemoryBarrier* mem, uint bufCount, nint buf, uint imgCount, nint img);
    [DllImport(Lib)] public static extern void vkCmdWriteTimestamp(nint cmd, uint stage, ulong pool, uint query);
    [DllImport(Lib)] public static extern void vkCmdResetQueryPool(nint cmd, ulong pool, uint first, uint count);
    [DllImport(Lib)] public static extern int vkQueueSubmit(nint queue, uint count, VkSubmitInfo* submits, ulong fence);
    [DllImport(Lib)] public static extern int vkQueueWaitIdle(nint queue);

    [DllImport(Lib)] public static extern void vkCmdCopyBuffer(nint cmd, ulong src, ulong dst, uint count, VkBufferCopy* regions);
    [DllImport(Lib)] public static extern void vkCmdFillBuffer(nint cmd, ulong dst, ulong offset, ulong size, uint data);
    [DllImport(Lib)] public static extern int vkCreateFence(nint device, VkFenceCreateInfo* info, nint alloc, ulong* fence);
    [DllImport(Lib)] public static extern void vkDestroyFence(nint device, ulong fence, nint alloc);
    [DllImport(Lib)] public static extern int vkResetFences(nint device, uint count, ulong* fences);
    [DllImport(Lib)] public static extern int vkGetFenceStatus(nint device, ulong fence);
    [DllImport(Lib)] public static extern int vkWaitForFences(nint device, uint count, ulong* fences, uint waitAll, ulong timeout);
    [DllImport(Lib)] public static extern int vkCreateSemaphore(nint device, VkSemaphoreCreateInfo* info, nint alloc, ulong* semaphore);
    [DllImport(Lib)] public static extern void vkDestroySemaphore(nint device, ulong semaphore, nint alloc);
    [DllImport(Lib)] public static extern int vkWaitSemaphores(nint device, VkSemaphoreWaitInfo* info, ulong timeout);
    [DllImport(Lib)] public static extern int vkSignalSemaphore(nint device, VkSemaphoreSignalInfo* info);
    [DllImport(Lib)] public static extern int vkGetSemaphoreCounterValue(nint device, ulong semaphore, ulong* value);
    [DllImport(Lib)] public static extern void vkResetQueryPool(nint device, ulong pool, uint first, uint count);
    [DllImport(Lib)] public static extern int vkCreateQueryPool(nint device, VkQueryPoolCreateInfo* info, nint alloc, ulong* pool);
    [DllImport(Lib)] public static extern void vkDestroyQueryPool(nint device, ulong pool, nint alloc);
    [DllImport(Lib)] public static extern int vkGetQueryPoolResults(nint device, ulong pool, uint first, uint count, nuint dataSize, void* data, ulong stride, uint flags);
}
