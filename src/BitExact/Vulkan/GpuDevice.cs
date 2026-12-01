using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using static BitExact.Vulkan.Vk;

namespace BitExact.Vulkan;

/// <summary>Static facts about one physical device, read once at enumeration.</summary>
public sealed record DeviceInfo(
    int Index, string Name, uint VendorId, uint DeviceId, string DeviceType, uint ApiVersion,
    uint DriverVersionRaw, uint DriverId, string DriverName, string DriverInfo, string Conformance,
    float TimestampPeriodNs, uint SubgroupSize,
    bool DenormPreserveF32, bool DenormFlushToZeroF32, bool RoundingRteF32, bool SignedZeroInfNanPreserveF32,
    uint DenormBehaviorIndependence)
{
    public string Vendor => VendorId switch
    {
        0x10DE => "NVIDIA", 0x1002 => "AMD", 0x8086 => "Intel", 0x13B5 => "ARM", 0x5143 => "Qualcomm",
        0x106B => "Apple", 0x10005 => "Mesa", _ => $"0x{VendorId:X4}",
    };

    /// <summary>Driver version decoded with the vendor's convention.</summary>
    public string DriverVersion => VendorId == 0x10DE
        ? $"{DriverVersionRaw >> 22}.{(DriverVersionRaw >> 14) & 0xFF}.{(DriverVersionRaw >> 6) & 0xFF}.{DriverVersionRaw & 0x3F}"
        : VersionString(DriverVersionRaw);

    public string Short => $"{Name} ({Vendor}, driver {DriverInfo})";

    /// <summary>Device extensions the driver reports.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];
    /// <summary>VK_KHR_shader_fma present and shaderFmaFloat32 true (single-rounding OpFmaKHR).</summary>
    public bool ShaderFmaFloat32 { get; init; }
    /// <summary>Vulkan 1.2 shaderBufferInt64Atomics.</summary>
    public bool BufferInt64Atomics { get; init; }
    /// <summary>VkPhysicalDeviceFeatures.shaderInt64.</summary>
    public bool ShaderInt64 { get; init; }
}

/// <summary>Optional features to enable when opening a device.</summary>
/// <remarks>With <c>Lanes</c>, the device also gets a second queue of the main
/// family (if it has one), a queue of an async compute family and one of a
/// dedicated transfer family (if they exist), timeline semaphores and host query
/// reset; buffers are then shared concurrently by all those families
/// (<see cref="GpuLane"/>). <c>AsyncPriority</c> is the queue priority of the
/// second main queue and of the async compute queue (the main queue has 1).</remarks>
/// <param name="ShaderInfo">Enable VK_AMD_shader_info if the device has it, so that
/// <see cref="GpuDevice.Disassembly"/> can return the driver's ISA for a pipeline.</param>
public sealed record DeviceOptions(bool Int64Atomics = false, bool ShaderFma = false, bool Lanes = false, float AsyncPriority = 1f, bool ShaderInfo = false);

/// <summary>
/// One Vulkan instance created with a chosen apiVersion. The apiVersion passed
/// in VkApplicationInfo is part of what the experiment varies, because drivers
/// may change default behaviour depending on it.
/// </summary>
public sealed unsafe class VkContext : IDisposable
{
    static VkContext()
    {
        NativeLibrary.SetDllImportResolver(typeof(Vk).Assembly, (name, asm, path) =>
        {
            if (name != "vulkan-1") return 0;
            string lib = OperatingSystem.IsWindows() ? "vulkan-1.dll"
                : OperatingSystem.IsMacOS() ? "libvulkan.1.dylib" : "libvulkan.so.1";
            return NativeLibrary.Load(lib, asm, path);
        });
    }

    public nint Instance { get; private set; }
    public uint RequestedApiVersion { get; }
    public IReadOnlyList<DeviceInfo> Devices { get; }
    readonly nint[] _physical;

    public VkContext(uint apiVersion, bool validation = false)
    {
        RequestedApiVersion = apiVersion;
        nint appName = Marshal.StringToHGlobalAnsi("gpu-bitexact");
        nint layerName = Marshal.StringToHGlobalAnsi("VK_LAYER_KHRONOS_validation");
        try
        {
            var app = new VkApplicationInfo
            {
                sType = ST_APPLICATION_INFO, pApplicationName = appName, applicationVersion = 1,
                pEngineName = appName, engineVersion = 1, apiVersion = apiVersion,
            };
            nint* layers = stackalloc nint[1];
            layers[0] = layerName;
            var ci = new VkInstanceCreateInfo
            {
                sType = ST_INSTANCE_CREATE_INFO, pApplicationInfo = (nint)(&app),
                enabledLayerCount = validation ? 1u : 0u, ppEnabledLayerNames = (nint)layers,
            };
            nint inst;
            Check(vkCreateInstance(&ci, 0, &inst), "vkCreateInstance");
            Instance = inst;
        }
        finally
        {
            Marshal.FreeHGlobal(appName);
            Marshal.FreeHGlobal(layerName);
        }

        uint n = 0;
        Check(vkEnumeratePhysicalDevices(Instance, &n, null), "vkEnumeratePhysicalDevices");
        _physical = new nint[n];
        fixed (nint* p = _physical) Check(vkEnumeratePhysicalDevices(Instance, &n, p), "vkEnumeratePhysicalDevices");
        var list = new List<DeviceInfo>();
        for (int i = 0; i < n; i++) list.Add(Query(i, _physical[i]));
        Devices = list;
    }

    static string Cstr(byte* p, int max)
    {
        int len = 0;
        while (len < max && p[len] != 0) len++;
        return Encoding.UTF8.GetString(p, len);
    }

    static DeviceInfo Query(int index, nint pd)
    {
        byte* props = stackalloc byte[1024];
        new Span<byte>(props, 1024).Clear();
        vkGetPhysicalDeviceProperties(pd, props);
        uint api = *(uint*)(props + 0), drv = *(uint*)(props + 4), vendor = *(uint*)(props + 8), devId = *(uint*)(props + 12);
        uint type = *(uint*)(props + 16);
        string name = Cstr(props + 20, 256);
        // VkPhysicalDeviceLimits starts at offset 296; timestampPeriod is at +424 inside it.
        float tsPeriod = *(float*)(props + 296 + 424);

        // Properties2 -> Vulkan11Properties -> Vulkan12Properties.
        byte* p2 = stackalloc byte[1024];
        byte* v11 = stackalloc byte[256];
        byte* v12 = stackalloc byte[1024];
        new Span<byte>(p2, 1024).Clear();
        new Span<byte>(v11, 256).Clear();
        new Span<byte>(v12, 1024).Clear();
        *(uint*)p2 = ST_PHYSICAL_DEVICE_PROPERTIES_2; *(nint*)(p2 + 8) = (nint)v11;
        *(uint*)v11 = ST_PHYSICAL_DEVICE_VULKAN_1_1_PROPERTIES; *(nint*)(v11 + 8) = (nint)v12;
        *(uint*)v12 = ST_PHYSICAL_DEVICE_VULKAN_1_2_PROPERTIES;
        vkGetPhysicalDeviceProperties2(pd, p2);
        uint subgroup = *(uint*)(v11 + 64);
        uint driverId = *(uint*)(v12 + 16);
        string driverName = Cstr(v12 + 20, 256);
        string driverInfo = Cstr(v12 + 276, 256);
        string conf = $"{v12[532]}.{v12[533]}.{v12[534]}.{v12[535]}";
        uint denormIndep = *(uint*)(v12 + 536);
        bool szinp32 = *(uint*)(v12 + 548) != 0;
        bool dp32 = *(uint*)(v12 + 560) != 0;
        bool ftz32 = *(uint*)(v12 + 572) != 0;
        bool rte32 = *(uint*)(v12 + 584) != 0;
        string typeName = type switch { 1 => "integrated", 2 => "discrete", 3 => "virtual", 4 => "cpu", _ => "other" };

        // Device extensions.
        uint ne = 0;
        vkEnumerateDeviceExtensionProperties(pd, 0, &ne, null);
        var extBytes = new byte[Math.Max(1, ne) * 260];
        var exts = new List<string>();
        fixed (byte* eb = extBytes)
        {
            vkEnumerateDeviceExtensionProperties(pd, 0, &ne, eb);
            for (int e = 0; e < ne; e++) exts.Add(Cstr(eb + e * 260, 256));
        }
        bool hasFma = exts.Contains("VK_KHR_shader_fma");

        // Features2 -> Vulkan12Features (-> ShaderFmaFeaturesKHR if the extension exists).
        byte* f2 = stackalloc byte[512];
        byte* f12 = stackalloc byte[512];
        byte* ffma = stackalloc byte[64];
        new Span<byte>(f2, 512).Clear(); new Span<byte>(f12, 512).Clear(); new Span<byte>(ffma, 64).Clear();
        *(uint*)f2 = ST_PHYSICAL_DEVICE_FEATURES_2; *(nint*)(f2 + 8) = (nint)f12;
        *(uint*)f12 = ST_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES;
        if (hasFma) { *(nint*)(f12 + 8) = (nint)ffma; *(uint*)ffma = ST_PHYSICAL_DEVICE_SHADER_FMA_FEATURES_KHR; }
        vkGetPhysicalDeviceFeatures2(pd, f2);
        // VkPhysicalDeviceFeatures starts at +16; shaderInt64 is member 40 (0-based).
        bool int64 = *(uint*)(f2 + 16 + 40 * 4) != 0;
        bool int64Atomics = *(uint*)(f12 + 16 + 5 * 4) != 0;
        bool fma32 = hasFma && *(uint*)(ffma + 16 + 4) != 0;
        return new DeviceInfo(index, name, vendor, devId, typeName, api, drv, driverId, driverName, driverInfo, conf,
            tsPeriod, subgroup, dp32, ftz32, rte32, szinp32, denormIndep)
        { Extensions = exts, ShaderFmaFloat32 = fma32, BufferInt64Atomics = int64Atomics, ShaderInt64 = int64 };
    }

    public GpuDevice Open(int index, DeviceOptions? options = null) => new(this, Devices[index], _physical[index], options ?? new DeviceOptions());

    public void Dispose()
    {
        if (Instance != 0) vkDestroyInstance(Instance, 0);
        Instance = 0;
    }
}

public enum MemoryKind
{
    /// <summary>CPU writes, GPU reads.</summary>
    Upload,
    /// <summary>GPU writes, CPU reads (host-cached when available).</summary>
    Readback,
    /// <summary>GPU only (benchmark outputs).</summary>
    DeviceOnly,
}

public sealed unsafe class GpuBuffer : IDisposable
{
    readonly nint _device;
    internal GpuDevice? Owner;
    internal ulong AllocSize;
    /// <summary>Memory type index the buffer lives in.</summary>
    public int MemoryType { get; internal set; }
    public ulong Handle { get; }
    public ulong Memory { get; }
    public ulong Size { get; }
    public void* Mapped { get; }

    internal GpuBuffer(nint device, ulong handle, ulong memory, ulong size, void* mapped)
    {
        _device = device; Handle = handle; Memory = memory; Size = size; Mapped = mapped;
    }

    public Span<T> AsSpan<T>() where T : unmanaged =>
        Mapped == null ? throw new InvalidOperationException("buffer is not host visible")
                       : new Span<T>(Mapped, (int)(Size / (ulong)sizeof(T)));

    public void Dispose()
    {
        // Work that timed out may still write this buffer: leave it to process exit.
        if (Owner is { Abandoned: true }) return;
        if (Owner is not null) { Owner.AllocatedBytes -= AllocSize; Owner = null; }
        if (Mapped != null) vkUnmapMemory(_device, Memory);
        vkDestroyBuffer(_device, Handle, 0);
        vkFreeMemory(_device, Memory, 0);
    }
}

/// <summary>
/// A logical device with one compute queue and a fixed pipeline layout:
/// set 0 = four storage buffers (bindings 0..3; kernels.slang uses 0 = input
/// and 1 = output), 16 bytes of push constants. Every kernel in this
/// repository uses that layout.
/// </summary>
public sealed unsafe partial class GpuDevice : IDisposable
{
    public DeviceInfo Info { get; }
    readonly nint _pd;
    internal readonly nint _device;
    readonly nint _queue;
    readonly uint _family;
    internal readonly ulong _setLayout, _pipeLayout;
    readonly ulong _cmdPool, _descPool, _descSet, _queryPool, _seqPool;
    public const int Bindings = 4;
    /// <summary>Distinct buffer bindings per RunSequence call (steps with the same
    /// buffers share one descriptor set, so a sequence may have many more steps).</summary>
    const uint MaxSequenceSteps = 4096;
    /// <summary>Steps per RunSequence call.</summary>
    public const int MaxSteps = 1 << 16;
    readonly nint _cmd;
    readonly uint _timestampBits;
    const uint MaxQueries = 2048;
    readonly Dictionary<(ulong, string), ulong> _pipelines = new();
    readonly List<ulong> _modules = new();
    internal readonly GpuBuffer _dummy;
    readonly uint _memTypeCount;
    readonly (uint Flags, uint Heap)[] _memTypes = new (uint, uint)[32];
    readonly ulong[] _heapSizes = new ulong[16];
    readonly uint[] _heapFlags = new uint[16];
    readonly uint[] _shareFamilies = [];
    internal readonly List<(string Name, uint Family, uint Index, uint Flags, uint TimestampBits)> _lanes = new();

    /// <summary>Bytes of device-local memory currently allocated for buffers of this device, and the peak since it was last reset.</summary>
    public ulong AllocatedBytes { get => _alloc; internal set { _alloc = value; if (value > PeakAllocatedBytes) PeakAllocatedBytes = value; } }
    ulong _alloc;
    public ulong PeakAllocatedBytes { get; set; }

    public DeviceOptions Options { get; }

    internal GpuDevice(VkContext ctx, DeviceInfo info, nint pd, DeviceOptions options)
    {
        Options = options;
        Info = info;
        _pd = pd;

        uint nq = 0;
        vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, null);
        var qf = new VkQueueFamilyProperties[nq];
        fixed (VkQueueFamilyProperties* q = qf) vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, q);
        _family = uint.MaxValue;
        // Prefer a queue family with compute; the first such family is the universal one on most drivers.
        for (uint i = 0; i < nq; i++)
            if ((qf[i].queueFlags & QUEUE_COMPUTE_BIT) != 0) { _family = i; break; }
        if (_family == uint.MaxValue) throw new InvalidOperationException("no compute queue");
        _timestampBits = qf[_family].timestampValidBits;

        byte* mp = stackalloc byte[528];
        vkGetPhysicalDeviceMemoryProperties(pd, mp);
        _memTypeCount = *(uint*)mp;
        for (int i = 0; i < _memTypeCount; i++)
            _memTypes[i] = (*(uint*)(mp + 4 + i * 8), *(uint*)(mp + 8 + i * 8));
        uint heapCount = *(uint*)(mp + 260);
        var heaps = new List<string>();
        for (int h = 0; h < heapCount; h++)
        {
            ulong size = *(ulong*)(mp + 264 + h * 16);
            uint flags = *(uint*)(mp + 272 + h * 16);
            _heapSizes[h] = size; _heapFlags[h] = flags;
            var types = Enumerable.Range(0, (int)_memTypeCount).Where(t => _memTypes[t].Heap == h)
                .Select(t => $"{t}:{((_memTypes[t].Flags & MEM_DEVICE_LOCAL) != 0 ? "D" : "")}{((_memTypes[t].Flags & MEM_HOST_VISIBLE) != 0 ? "V" : "")}{((_memTypes[t].Flags & MEM_HOST_CACHED) != 0 ? "C" : "")}");
            heaps.Add($"heap {h} {size / (1024 * 1024)} MiB{((flags & 1) != 0 ? " device-local" : "")} [types {string.Join(" ", types)}]");
        }
        MemoryLayout = string.Join("; ", heaps);
        HeapCount = (int)heapCount;
        QueueFamilies = string.Join("; ", qf.Select((q, i) =>
            $"family {i}: {((q.queueFlags & QUEUE_GRAPHICS_BIT) != 0 ? "G" : "")}{((q.queueFlags & QUEUE_COMPUTE_BIT) != 0 ? "C" : "")}{((q.queueFlags & QUEUE_TRANSFER_BIT) != 0 ? "T" : "")} x{q.queueCount}, timestamp bits {q.timestampValidBits}"));

        float* prio = stackalloc float[4];
        prio[0] = 1.0f; prio[1] = options.AsyncPriority; prio[2] = options.AsyncPriority; prio[3] = 1.0f;
        var qcis = stackalloc VkDeviceQueueCreateInfo[3];
        uint nqci = 1;
        uint mainCount = options.Lanes ? Math.Min(2u, qf[_family].queueCount) : 1u;
        qcis[0] = new VkDeviceQueueCreateInfo { sType = ST_DEVICE_QUEUE_CREATE_INFO, queueFamilyIndex = _family, queueCount = mainCount, pQueuePriorities = (nint)prio };
        _lanes.Add(("main", _family, 0, qf[_family].queueFlags, qf[_family].timestampValidBits));
        if (mainCount > 1) _lanes.Add(("main-2", _family, 1, qf[_family].queueFlags, qf[_family].timestampValidBits));
        if (options.Lanes)
        {
            for (uint i = 0; i < nq; i++)
                if (i != _family && (qf[i].queueFlags & QUEUE_COMPUTE_BIT) != 0 && (qf[i].queueFlags & QUEUE_GRAPHICS_BIT) == 0)
                {
                    qcis[nqci++] = new VkDeviceQueueCreateInfo { sType = ST_DEVICE_QUEUE_CREATE_INFO, queueFamilyIndex = i, queueCount = 1, pQueuePriorities = (nint)(prio + 2) };
                    _lanes.Add(("async-compute", i, 0, qf[i].queueFlags, qf[i].timestampValidBits));
                    break;
                }
            for (uint i = 0; i < nq; i++)
                if ((qf[i].queueFlags & (QUEUE_COMPUTE_BIT | QUEUE_GRAPHICS_BIT)) == 0 && (qf[i].queueFlags & QUEUE_TRANSFER_BIT) != 0)
                {
                    qcis[nqci++] = new VkDeviceQueueCreateInfo { sType = ST_DEVICE_QUEUE_CREATE_INFO, queueFamilyIndex = i, queueCount = 1, pQueuePriorities = (nint)(prio + 3) };
                    _lanes.Add(("transfer", i, 0, qf[i].queueFlags, qf[i].timestampValidBits));
                    break;
                }
            _shareFamilies = _lanes.Select(l => l.Family).Distinct().ToArray();
        }
        var dci = new VkDeviceCreateInfo { sType = ST_DEVICE_CREATE_INFO, queueCreateInfoCount = nqci, pQueueCreateInfos = (nint)qcis };
        // Optional features: Features2 (shaderInt64) -> Vulkan12Features (int64 atomics) -> FMA.
        byte* f2 = stackalloc byte[512];
        byte* f12 = stackalloc byte[512];
        byte* ffma = stackalloc byte[64];
        new Span<byte>(f2, 512).Clear(); new Span<byte>(f12, 512).Clear(); new Span<byte>(ffma, 64).Clear();
        nint fmaName = Marshal.StringToHGlobalAnsi("VK_KHR_shader_fma");
        nint infoName = Marshal.StringToHGlobalAnsi("VK_AMD_shader_info");
        nint execName = Marshal.StringToHGlobalAnsi("VK_KHR_pipeline_executable_properties");
        nint* extNames = stackalloc nint[3];
        uint extCount = 0;
        if (options.ShaderFma) extNames[extCount++] = fmaName;
        _hasShaderInfo = options.ShaderInfo && info.Extensions.Contains("VK_AMD_shader_info");
        if (_hasShaderInfo) extNames[extCount++] = infoName;
        // VK_KHR_pipeline_executable_properties: the driver's statistics and
        // internal representations (NVIDIA has no VK_AMD_shader_info).
        _hasExecInfo = options.ShaderInfo && info.Extensions.Contains("VK_KHR_pipeline_executable_properties");
        if (_hasExecInfo) extNames[extCount++] = execName;
        byte* fpe = stackalloc byte[24];
        new Span<byte>(fpe, 24).Clear();
        dci.enabledExtensionCount = extCount;
        dci.ppEnabledExtensionNames = (nint)extNames;
        if (options.Int64Atomics || options.ShaderFma || options.Lanes)
        {
            *(uint*)f2 = ST_PHYSICAL_DEVICE_FEATURES_2; *(nint*)(f2 + 8) = (nint)f12;
            *(uint*)f12 = ST_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES;
            if (options.Lanes)
            {
                *(uint*)(f12 + 16 + 36 * 4) = 1;         // hostQueryReset
                *(uint*)(f12 + 16 + 37 * 4) = 1;         // timelineSemaphore
            }
            if (options.Int64Atomics)
            {
                *(uint*)(f2 + 16 + 40 * 4) = 1;          // shaderInt64
                *(uint*)(f12 + 16 + 5 * 4) = 1;          // shaderBufferInt64Atomics
            }
            if (options.ShaderFma)
            {
                *(nint*)(f12 + 8) = (nint)ffma;
                *(uint*)ffma = ST_PHYSICAL_DEVICE_SHADER_FMA_FEATURES_KHR;
                *(uint*)(ffma + 20) = 1;                 // shaderFmaFloat32
            }
            dci.pNext = (nint)f2;
        }
        if (_hasExecInfo)
        {
            *(uint*)fpe = 1000269000u;                  // VkPhysicalDevicePipelineExecutablePropertiesFeaturesKHR
            *(nint*)(fpe + 8) = dci.pNext;
            *(uint*)(fpe + 16) = 1;                      // pipelineExecutableInfo
            dci.pNext = (nint)fpe;
        }
        nint dev;
        try { Check(vkCreateDevice(pd, &dci, 0, &dev), "vkCreateDevice"); }
        finally { Marshal.FreeHGlobal(fmaName); Marshal.FreeHGlobal(infoName); Marshal.FreeHGlobal(execName); }
        _device = dev;
        nint queue;
        vkGetDeviceQueue(_device, _family, 0, &queue);
        _queue = queue;

        var cpci = new VkCommandPoolCreateInfo { sType = ST_COMMAND_POOL_CREATE_INFO, flags = CMD_POOL_RESET_COMMAND_BUFFER, queueFamilyIndex = _family };
        ulong pool;
        Check(vkCreateCommandPool(_device, &cpci, 0, &pool), "vkCreateCommandPool");
        _cmdPool = pool;
        var cbai = new VkCommandBufferAllocateInfo { sType = ST_COMMAND_BUFFER_ALLOCATE_INFO, commandPool = _cmdPool, commandBufferCount = 1 };
        nint cmd;
        Check(vkAllocateCommandBuffers(_device, &cbai, &cmd), "vkAllocateCommandBuffers");
        _cmd = cmd;

        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (uint b = 0; b < Bindings; b++)
            bindings[b] = new VkDescriptorSetLayoutBinding { binding = b, descriptorType = DESCRIPTOR_TYPE_STORAGE_BUFFER, descriptorCount = 1, stageFlags = SHADER_STAGE_COMPUTE };
        var dslci = new VkDescriptorSetLayoutCreateInfo { sType = ST_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = Bindings, pBindings = (nint)bindings };
        ulong setLayout;
        Check(vkCreateDescriptorSetLayout(_device, &dslci, 0, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var pcr = new VkPushConstantRange { stageFlags = SHADER_STAGE_COMPUTE, offset = 0, size = 16 };
        var plci = new VkPipelineLayoutCreateInfo { sType = ST_PIPELINE_LAYOUT_CREATE_INFO, setLayoutCount = 1, pSetLayouts = (nint)(&setLayout), pushConstantRangeCount = 1, pPushConstantRanges = (nint)(&pcr) };
        ulong pipeLayout;
        Check(vkCreatePipelineLayout(_device, &plci, 0, &pipeLayout), "vkCreatePipelineLayout");
        _pipeLayout = pipeLayout;

        var ps = new VkDescriptorPoolSize { type = DESCRIPTOR_TYPE_STORAGE_BUFFER, descriptorCount = Bindings };
        var dpci = new VkDescriptorPoolCreateInfo { sType = ST_DESCRIPTOR_POOL_CREATE_INFO, maxSets = 1, poolSizeCount = 1, pPoolSizes = (nint)(&ps) };
        ulong descPool;
        Check(vkCreateDescriptorPool(_device, &dpci, 0, &descPool), "vkCreateDescriptorPool");
        _descPool = descPool;
        var dsai = new VkDescriptorSetAllocateInfo { sType = ST_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = _descPool, descriptorSetCount = 1, pSetLayouts = (nint)(&setLayout) };
        ulong set;
        Check(vkAllocateDescriptorSets(_device, &dsai, &set), "vkAllocateDescriptorSets");
        _descSet = set;

        var sps = new VkDescriptorPoolSize { type = DESCRIPTOR_TYPE_STORAGE_BUFFER, descriptorCount = Bindings * MaxSequenceSteps };
        var sdpci = new VkDescriptorPoolCreateInfo { sType = ST_DESCRIPTOR_POOL_CREATE_INFO, maxSets = MaxSequenceSteps, poolSizeCount = 1, pPoolSizes = (nint)(&sps) };
        ulong seqPool;
        Check(vkCreateDescriptorPool(_device, &sdpci, 0, &seqPool), "vkCreateDescriptorPool");
        _seqPool = seqPool;

        var qpci = new VkQueryPoolCreateInfo { sType = ST_QUERY_POOL_CREATE_INFO, queryType = QUERY_TYPE_TIMESTAMP, queryCount = MaxQueries };
        ulong qp;
        Check(vkCreateQueryPool(_device, &qpci, 0, &qp), "vkCreateQueryPool");
        _queryPool = qp;

        _dummy = CreateBuffer(256, MemoryKind.Upload);
    }

    /// <summary>Memory heaps and their types (D device-local, V host-visible, C cached).</summary>
    public string MemoryLayout { get; }
    /// <summary>Queue families: G graphics, C compute, T transfer, queue count, timestamp bits.</summary>
    public string QueueFamilies { get; }
    public int HeapCount { get; }
    public int MemoryTypeCount => (int)_memTypeCount;
    /// <summary>Property flags and heap of memory type <paramref name="i"/>.</summary>
    public (uint Flags, int Heap) MemoryTypeInfo(int i) => (_memTypes[i].Flags, (int)_memTypes[i].Heap);
    /// <summary>Size in bytes and flags (1 = device-local) of heap <paramref name="h"/>.</summary>
    public (ulong Size, uint Flags) HeapInfo(int h) => (_heapSizes[h], _heapFlags[h]);
    /// <summary>Names of the queues opened (main, main-2, async-compute, transfer).</summary>
    public IReadOnlyList<string> LaneNames => _lanes.Select(l => l.Name).ToArray();

    /// <summary>Memory type index chosen for <see cref="MemoryKind.DeviceOnly"/> buffers (-1 before the first).</summary>
    public int DeviceOnlyType { get; private set; } = -1;

    /// <summary>Submissions made by <see cref="RunSequence"/> and <see cref="Dispatch"/>, each followed by a host wait.</summary>
    public long Submits;

    public bool HasTimestamps => _timestampBits > 0 && Info.TimestampPeriodNs > 0;

    int FindMemoryType(uint bits, uint required, uint preferred)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            uint want = pass == 0 ? required | preferred : required;
            for (int i = 0; i < _memTypeCount; i++)
                if ((bits & (1u << i)) != 0 && (_memTypes[i].Flags & want) == want)
                    return i;
        }
        return -1;
    }

    ulong NewBuffer(ulong size, out VkMemoryRequirements req)
    {
        var bci = new VkBufferCreateInfo { sType = ST_BUFFER_CREATE_INFO, size = size, usage = BUFFER_USAGE_STORAGE | BUFFER_USAGE_INDIRECT | BUFFER_USAGE_TRANSFER_SRC | BUFFER_USAGE_TRANSFER_DST };
        uint* fams = stackalloc uint[4];
        if (_shareFamilies.Length > 1)
        {
            for (int i = 0; i < _shareFamilies.Length; i++) fams[i] = _shareFamilies[i];
            bci.sharingMode = SHARING_CONCURRENT; bci.queueFamilyIndexCount = (uint)_shareFamilies.Length; bci.pQueueFamilyIndices = (nint)fams;
        }
        ulong buf;
        Check(vkCreateBuffer(_device, &bci, 0, &buf), "vkCreateBuffer");
        VkMemoryRequirements r;
        vkGetBufferMemoryRequirements(_device, buf, &r);
        req = r;
        return buf;
    }

    /// <summary>A buffer in memory type <paramref name="type"/> (index as in <see cref="MemoryTypeInfo"/>);
    /// null if buffers cannot use that type or the allocation fails.</summary>
    public GpuBuffer? CreateBufferOfType(ulong size, int type)
    {
        ulong buf = NewBuffer(size, out var req);
        if ((req.memoryTypeBits & (1u << type)) == 0) { vkDestroyBuffer(_device, buf, 0); return null; }
        var mai = new VkMemoryAllocateInfo { sType = ST_MEMORY_ALLOCATE_INFO, allocationSize = req.size, memoryTypeIndex = (uint)type };
        ulong mem;
        if (vkAllocateMemory(_device, &mai, 0, &mem) != 0) { vkDestroyBuffer(_device, buf, 0); return null; }
        Check(vkBindBufferMemory(_device, buf, mem, 0), "vkBindBufferMemory");
        void* mapped = null;
        if ((_memTypes[type].Flags & MEM_HOST_VISIBLE) != 0)
            Check(vkMapMemory(_device, mem, 0, size, 0, &mapped), "vkMapMemory");
        ulong dl = (_memTypes[type].Flags & MEM_DEVICE_LOCAL) != 0 ? req.size : 0;
        AllocatedBytes += dl;
        return new GpuBuffer(_device, buf, mem, size, mapped) { Owner = this, AllocSize = dl, MemoryType = type };
    }

    public GpuBuffer CreateBuffer(ulong size, MemoryKind kind)
    {
        ulong buf = NewBuffer(size, out var req);
        (uint required, uint preferred) = kind switch
        {
            MemoryKind.Upload => (MEM_HOST_VISIBLE | MEM_HOST_COHERENT, MEM_DEVICE_LOCAL),
            MemoryKind.Readback => (MEM_HOST_VISIBLE | MEM_HOST_COHERENT, MEM_HOST_CACHED),
            _ => (MEM_DEVICE_LOCAL, 0u),
        };
        int type = FindMemoryType(req.memoryTypeBits, required, preferred);
        if (kind == MemoryKind.DeviceOnly) DeviceOnlyType = type;
        if (type < 0 && kind == MemoryKind.Upload)
            type = FindMemoryType(req.memoryTypeBits, MEM_HOST_VISIBLE | MEM_HOST_COHERENT, 0);
        if (type < 0) throw new InvalidOperationException($"no memory type for {kind}");
        var mai = new VkMemoryAllocateInfo { sType = ST_MEMORY_ALLOCATE_INFO, allocationSize = req.size, memoryTypeIndex = (uint)type };
        ulong mem;
        int r = vkAllocateMemory(_device, &mai, 0, &mem);
        if (r != 0 && kind == MemoryKind.Upload)
        {
            // Device-local host-visible heaps can be small (256 MiB BAR); fall back.
            mai.memoryTypeIndex = (uint)FindMemoryType(req.memoryTypeBits, MEM_HOST_VISIBLE | MEM_HOST_COHERENT, 0);
            r = vkAllocateMemory(_device, &mai, 0, &mem);
        }
        Check(r, "vkAllocateMemory");
        Check(vkBindBufferMemory(_device, buf, mem, 0), "vkBindBufferMemory");
        void* mapped = null;
        if ((_memTypes[mai.memoryTypeIndex].Flags & MEM_HOST_VISIBLE) != 0)
            Check(vkMapMemory(_device, mem, 0, size, 0, &mapped), "vkMapMemory");
        ulong dl = (_memTypes[mai.memoryTypeIndex].Flags & MEM_DEVICE_LOCAL) != 0 ? req.size : 0;
        AllocatedBytes += dl;
        return new GpuBuffer(_device, buf, mem, size, mapped) { Owner = this, AllocSize = dl, MemoryType = (int)mai.memoryTypeIndex };
    }

    public ulong LoadModule(byte[] spirv)
    {
        ulong module;
        fixed (byte* code = spirv)
        {
            var smci = new VkShaderModuleCreateInfo { sType = ST_SHADER_MODULE_CREATE_INFO, codeSize = (nuint)spirv.Length, pCode = (nint)code };
            Check(vkCreateShaderModule(_device, &smci, 0, &module), "vkCreateShaderModule");
        }
        _modules.Add(module);
        return module;
    }

    bool _hasShaderInfo, _hasExecInfo;

    T Fn<T>(string name) where T : unmanaged
    {
        nint n = Marshal.StringToHGlobalAnsi(name);
        try { nint p = vkGetDeviceProcAddr(_device, n); return *(T*)&p; }
        finally { Marshal.FreeHGlobal(n); }
    }

    static string Fixed(byte* p, int max)
    {
        int n = 0;
        while (n < max && p[n] != 0) n++;
        return System.Text.Encoding.UTF8.GetString(p, n);
    }

    /// <summary>
    /// VK_KHR_pipeline_executable_properties for a pipeline made by
    /// <see cref="InspectionPipeline"/> on a device opened with
    /// <see cref="DeviceOptions.ShaderInfo"/>: per executable its statistics
    /// (registers, instructions, spills where the driver reports them) and the
    /// text internal representations. Null if not available.
    /// </summary>
    public string? ExecutableInfo(ulong pipeline)
    {
        if (!_hasExecInfo) return null;
        var getProps = Fn<nint>("vkGetPipelineExecutablePropertiesKHR");
        var getStats = Fn<nint>("vkGetPipelineExecutableStatisticsKHR");
        var getReps = Fn<nint>("vkGetPipelineExecutableInternalRepresentationsKHR");
        if (getProps == 0 || getStats == 0) return null;
        var fProps = (delegate* unmanaged<nint, byte*, uint*, byte*, int>)getProps;
        var fStats = (delegate* unmanaged<nint, byte*, uint*, byte*, int>)getStats;
        var fReps = (delegate* unmanaged<nint, byte*, uint*, byte*, int>)getReps;
        var sb = new System.Text.StringBuilder();
        byte* pinfo = stackalloc byte[24];
        new Span<byte>(pinfo, 24).Clear();
        *(uint*)pinfo = 1000269001u; *(ulong*)(pinfo + 16) = pipeline;     // VkPipelineInfoKHR
        uint count = 0;
        if (fProps(_device, pinfo, &count, null) != 0 || count == 0) return null;
        byte* einfo = stackalloc byte[32];
        const int PS = 536;
        var props = new byte[PS * count];
        fixed (byte* pp = props)
        {
            for (int i = 0; i < count; i++) *(uint*)(pp + PS * i) = 1000269002u;
            if (fProps(_device, pinfo, &count, pp) != 0) return null;
            for (uint e = 0; e < count; e++)
            {
                byte* x = pp + PS * e;
                sb.AppendLine($"## executable {e}: {Fixed(x + 20, 256)} ({Fixed(x + 276, 256)}), subgroup size {*(uint*)(x + 532)}");
                new Span<byte>(einfo, 32).Clear();
                *(uint*)einfo = 1000269003u; *(ulong*)(einfo + 16) = pipeline; *(uint*)(einfo + 24) = e;
                uint ns = 0;
                if (fStats(_device, einfo, &ns, null) == 0 && ns > 0)
                {
                    const int SS = 544;
                    var st = new byte[SS * ns];
                    fixed (byte* sp = st)
                    {
                        for (int i = 0; i < ns; i++) *(uint*)(sp + SS * i) = 1000269004u;
                        if (fStats(_device, einfo, &ns, sp) == 0)
                            for (int i = 0; i < ns; i++)
                            {
                                byte* s = sp + SS * i;
                                uint fmt = *(uint*)(s + 528);
                                string v = fmt switch
                                {
                                    0 => (*(uint*)(s + 536) != 0).ToString(),
                                    1 => (*(long*)(s + 536)).ToString(),
                                    2 => (*(ulong*)(s + 536)).ToString(),
                                    _ => (*(double*)(s + 536)).ToString("G6"),
                                };
                                sb.AppendLine($"stat {Fixed(s + 16, 256)} = {v}");
                            }
                    }
                }
                uint nr = 0;
                if (getReps != 0 && fReps(_device, einfo, &nr, null) == 0 && nr > 0)
                {
                    const int RS = 552;
                    var rp = new byte[RS * nr];
                    fixed (byte* r = rp)
                    {
                        for (int i = 0; i < nr; i++) *(uint*)(r + RS * i) = 1000269005u;
                        if (fReps(_device, einfo, &nr, r) == 0)
                        {
                            var bufs = new byte[nr][];
                            var handles = new System.Runtime.InteropServices.GCHandle[nr];
                            for (int i = 0; i < nr; i++)
                            {
                                ulong size = *(ulong*)(r + RS * i + 536);
                                bufs[i] = new byte[Math.Max(size, 1)];
                                handles[i] = System.Runtime.InteropServices.GCHandle.Alloc(bufs[i], System.Runtime.InteropServices.GCHandleType.Pinned);
                                *(nint*)(r + RS * i + 544) = handles[i].AddrOfPinnedObject();
                            }
                            try
                            {
                                fReps(_device, einfo, &nr, r);
                                for (int i = 0; i < nr; i++)
                                    {
                                        byte* q = r + RS * i;
                                        bool text = *(uint*)(q + 528) != 0;
                                        ulong size = *(ulong*)(q + 536);
                                        sb.AppendLine($"### representation {Fixed(q + 16, 256)} ({Fixed(q + 272, 256)}), {size} bytes{(text ? "" : ", binary")}");
                                        if (text) sb.AppendLine(System.Text.Encoding.UTF8.GetString(bufs[i], 0, (int)Math.Min(size, (ulong)bufs[i].Length)).TrimEnd('\0'));
                                    }
                            }
                            finally { foreach (var h in handles) h.Free(); }
                        }
                    }
                }
            }
        }
        return sb.ToString();
    }

    /// <summary>The driver's disassembly of a compute pipeline (VK_AMD_shader_info,
    /// VK_SHADER_INFO_TYPE_DISASSEMBLY_AMD), or null if the device was not opened
    /// with <see cref="DeviceOptions.ShaderInfo"/> or does not have the extension.</summary>
    public string? Disassembly(ulong pipeline)
    {
        if (!_hasShaderInfo) return null;
        nint name = Marshal.StringToHGlobalAnsi("vkGetShaderInfoAMD");
        nint fp;
        try { fp = vkGetDeviceProcAddr(_device, name); }
        finally { Marshal.FreeHGlobal(name); }
        if (fp == 0) return null;
        var f = (delegate* unmanaged<nint, ulong, uint, uint, nuint*, byte*, int>)fp;
        nuint size = 0;
        if (f(_device, pipeline, SHADER_STAGE_COMPUTE, 2u, &size, null) != 0 || size == 0) return null;
        var buf = new byte[(int)size];
        fixed (byte* b = buf)
            if (f(_device, pipeline, SHADER_STAGE_COMPUTE, 2u, &size, b) != 0) return null;
        return System.Text.Encoding.ASCII.GetString(buf, 0, (int)size).TrimEnd('\0');
    }

    readonly List<ulong> _inspectPipes = new(), _inspectPipeLayouts = new(), _inspectSetLayouts = new();

    /// <summary>
    /// A compute pipeline with its own layout, for looking at the driver's code
    /// (<see cref="Disassembly"/>) of a module that does not follow this
    /// runner's fixed layout. <paramref name="bindings"/> lists (set, binding,
    /// VkDescriptorType, count); the push-constant range is the device's
    /// maxPushConstantsSize. <see cref="DispatchInspection"/> runs it.
    /// </summary>
    public ulong InspectionPipeline(ulong module, string entry, IReadOnlyList<(uint Set, uint Binding, uint Type, uint Count)> bindings)
    {
        byte* props = stackalloc byte[1024];
        vkGetPhysicalDeviceProperties(_pd, props);
        uint maxPush = *(uint*)(props + 328);          // VkPhysicalDeviceLimits.maxPushConstantsSize
        uint sets = bindings.Count == 0 ? 0 : bindings.Max(b => b.Set) + 1;
        var layouts = new ulong[Math.Max(sets, 1)];
        for (uint s = 0; s < sets; s++)
        {
            var mine = bindings.Where(b => b.Set == s).ToArray();
            var lb = new VkDescriptorSetLayoutBinding[Math.Max(mine.Length, 1)];
            for (int i = 0; i < mine.Length; i++)
                lb[i] = new VkDescriptorSetLayoutBinding { binding = mine[i].Binding, descriptorType = mine[i].Type, descriptorCount = Math.Max(mine[i].Count, 1), stageFlags = SHADER_STAGE_COMPUTE };
            ulong l;
            fixed (VkDescriptorSetLayoutBinding* plb = lb)
            {
                var ci = new VkDescriptorSetLayoutCreateInfo { sType = ST_DESCRIPTOR_SET_LAYOUT_CREATE_INFO, bindingCount = (uint)mine.Length, pBindings = (nint)plb };
                Check(vkCreateDescriptorSetLayout(_device, &ci, 0, &l), "vkCreateDescriptorSetLayout");
            }
            layouts[s] = l;
            _inspectSetLayouts.Add(l);
        }
        var pcr = new VkPushConstantRange { stageFlags = SHADER_STAGE_COMPUTE, offset = 0, size = maxPush };
        ulong pl;
        fixed (ulong* pls = layouts)
        {
            var plci = new VkPipelineLayoutCreateInfo { sType = ST_PIPELINE_LAYOUT_CREATE_INFO, setLayoutCount = sets, pSetLayouts = (nint)pls, pushConstantRangeCount = 1, pPushConstantRanges = (nint)(&pcr) };
            Check(vkCreatePipelineLayout(_device, &plci, 0, &pl), "vkCreatePipelineLayout");
        }
        _inspectPipeLayouts.Add(pl);
        nint name = Marshal.StringToHGlobalAnsi(entry);
        try
        {
            var cpci = new VkComputePipelineCreateInfo
            {
                sType = ST_COMPUTE_PIPELINE_CREATE_INFO,
                stage = new VkPipelineShaderStageCreateInfo { sType = ST_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_COMPUTE, module = module, pName = name },
                layout = pl, basePipelineIndex = -1,
                flags = _hasExecInfo ? 0xC0u : 0u,   // capture statistics and internal representations
            };
            ulong pipe;
            Check(vkCreateComputePipelines(_device, 0, 1, &cpci, 0, &pipe), $"vkCreateComputePipelines({entry})");
            _inspectPipes.Add(pipe);
            _inspectLayout[pipe] = (pl, layouts, bindings.ToArray());
            return pipe;
        }
        finally { Marshal.FreeHGlobal(name); }
    }

    readonly Dictionary<ulong, (ulong Layout, ulong[] SetLayouts, (uint Set, uint Binding, uint Type, uint Count)[] Bindings)> _inspectLayout = new();

    /// <summary>
    /// One dispatch of a pipeline made by <see cref="InspectionPipeline"/> whose
    /// bindings are all single storage buffers: <paramref name="buffers"/> maps
    /// (set, binding) to a buffer, <paramref name="push"/> is copied to the
    /// push constants from offset 0. Waits at most <paramref name="timeoutMs"/>
    /// for the fence. Returns the GPU time in microseconds (NaN without
    /// timestamps) or throws with the VkResult (a lost device is
    /// VK_ERROR_DEVICE_LOST, -4; a timeout, VK_TIMEOUT, throws TimeoutException
    /// and sets <see cref="Abandoned"/>). With
    /// <paramref name="whileWaiting"/>, the fence is polled every 5 ms and the
    /// callback runs between polls (and once after the wait).
    /// </summary>
    public double DispatchInspection(ulong pipeline, IReadOnlyDictionary<(uint Set, uint Binding), GpuBuffer> buffers, ReadOnlySpan<byte> push, uint groupsX, uint groupsY = 1, uint groupsZ = 1, uint timeoutMs = 20000, Action? whileWaiting = null)
    {
        var (layout, setLayouts, bindings) = _inspectLayout[pipeline];
        if (bindings.Any(b => b.Type != DESCRIPTOR_TYPE_STORAGE_BUFFER || b.Count > 1))
            throw new NotSupportedException("only single storage-buffer bindings");
        var ps = new VkDescriptorPoolSize { type = DESCRIPTOR_TYPE_STORAGE_BUFFER, descriptorCount = (uint)Math.Max(bindings.Length, 1) };
        var dpci = new VkDescriptorPoolCreateInfo { sType = ST_DESCRIPTOR_POOL_CREATE_INFO, maxSets = (uint)setLayouts.Length, poolSizeCount = 1, pPoolSizes = (nint)(&ps) };
        ulong pool, fence = 0;
        Check(vkCreateDescriptorPool(_device, &dpci, 0, &pool), "vkCreateDescriptorPool");
        try
        {
            var sets = new ulong[setLayouts.Length];
            for (int s = 0; s < setLayouts.Length; s++)
            {
                ulong l = setLayouts[s], set;
                var ai = new VkDescriptorSetAllocateInfo { sType = ST_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = pool, descriptorSetCount = 1, pSetLayouts = (nint)(&l) };
                Check(vkAllocateDescriptorSets(_device, &ai, &set), "vkAllocateDescriptorSets");
                sets[s] = set;
            }
            var infos = new VkDescriptorBufferInfo[Math.Max(bindings.Length, 1)];
            var writes = new VkWriteDescriptorSet[Math.Max(bindings.Length, 1)];
            fixed (VkDescriptorBufferInfo* pi = infos)
            fixed (VkWriteDescriptorSet* pw = writes)
            {
                for (int i = 0; i < bindings.Length; i++)
                {
                    var b = bindings[i];
                    var buf = buffers.TryGetValue((b.Set, b.Binding), out var x) ? x : _dummy;
                    pi[i] = new VkDescriptorBufferInfo { buffer = buf.Handle, offset = 0, range = buf.Size };
                    pw[i] = new VkWriteDescriptorSet { sType = ST_WRITE_DESCRIPTOR_SET, dstSet = sets[b.Set], dstBinding = b.Binding, descriptorCount = 1, descriptorType = DESCRIPTOR_TYPE_STORAGE_BUFFER, pBufferInfo = (nint)(pi + i) };
                }
                vkUpdateDescriptorSets(_device, (uint)bindings.Length, pw, 0, 0);
            }
            bool ts = HasTimestamps;
            Check(vkResetCommandBuffer(_cmd, 0), "vkResetCommandBuffer");
            var begin = new VkCommandBufferBeginInfo { sType = ST_COMMAND_BUFFER_BEGIN_INFO, flags = CMD_BUFFER_USAGE_ONE_TIME_SUBMIT };
            Check(vkBeginCommandBuffer(_cmd, &begin), "vkBeginCommandBuffer");
            if (ts) vkCmdResetQueryPool(_cmd, _queryPool, 0, 2);
            vkCmdBindPipeline(_cmd, PIPELINE_BIND_POINT_COMPUTE, pipeline);
            fixed (ulong* ps2 = sets)
                if (sets.Length > 0) vkCmdBindDescriptorSets(_cmd, PIPELINE_BIND_POINT_COMPUTE, layout, 0, (uint)sets.Length, ps2, 0, null);
            if (push.Length > 0)
                fixed (byte* pp = push) vkCmdPushConstants(_cmd, layout, SHADER_STAGE_COMPUTE, 0, (uint)push.Length, pp);
            if (ts) vkCmdWriteTimestamp(_cmd, STAGE_TOP_OF_PIPE, _queryPool, 0);
            vkCmdDispatch(_cmd, groupsX, groupsY, groupsZ);
            if (ts) vkCmdWriteTimestamp(_cmd, STAGE_BOTTOM_OF_PIPE, _queryPool, 1);
            var toHost = new VkMemoryBarrier { sType = ST_MEMORY_BARRIER, srcAccessMask = ACCESS_SHADER_WRITE, dstAccessMask = ACCESS_HOST_READ };
            vkCmdPipelineBarrier(_cmd, STAGE_COMPUTE_SHADER, STAGE_HOST, 0, 1, &toHost, 0, 0, 0, 0);
            Check(vkEndCommandBuffer(_cmd), "vkEndCommandBuffer");
            var fci = new VkFenceCreateInfo { sType = ST_FENCE_CREATE_INFO };
            Check(vkCreateFence(_device, &fci, 0, &fence), "vkCreateFence");
            nint cmd = _cmd;
            var submit = new VkSubmitInfo { sType = ST_SUBMIT_INFO, commandBufferCount = 1, pCommandBuffers = (nint)(&cmd) };
            Check(vkQueueSubmit(_queue, 1, &submit, fence), "vkQueueSubmit");
            Submits++;
            int r;
            if (whileWaiting is null) r = vkWaitForFences(_device, 1, &fence, 1, timeoutMs * 1_000_000UL);
            else
            {
                // Poll every 5 ms so the caller can watch host-visible memory during the dispatch.
                var t = System.Diagnostics.Stopwatch.StartNew();
                while ((r = vkWaitForFences(_device, 1, &fence, 1, 5_000_000UL)) == 2 && t.ElapsedMilliseconds < timeoutMs) whileWaiting();
                whileWaiting();
            }
            if (r == 2)
            {
                // VK_TIMEOUT: the dispatch may still be running (lavapipe, or a GPU before its
                // TDR). Nothing it can touch may be freed: see Abandoned.
                Abandoned = true;
                throw new TimeoutException($"vkWaitForFences returned {r} (VK_TIMEOUT) after {timeoutMs} ms; device abandoned");
            }
            if (r != 0) throw new InvalidOperationException($"vkWaitForFences returned {r}");
            if (!ts) return double.NaN;
            var stamps = new ulong[2];
            fixed (ulong* sp = stamps)
                Check(vkGetQueryPoolResults(_device, _queryPool, 0, 2, 16, sp, 8, QUERY_RESULT_64 | QUERY_RESULT_WAIT), "vkGetQueryPoolResults");
            ulong mask = _timestampBits >= 64 ? ulong.MaxValue : (1UL << (int)_timestampBits) - 1;
            return ((stamps[1] - stamps[0]) & mask) * Info.TimestampPeriodNs / 1000.0;
        }
        finally
        {
            if (!Abandoned)
            {
                if (fence != 0) vkDestroyFence(_device, fence, 0);
                vkDestroyDescriptorPool(_device, pool, 0);
            }
        }
    }

    public ulong Pipeline(ulong module, string entry)
    {
        if (_pipelines.TryGetValue((module, entry), out var p)) return p;
        nint name = Marshal.StringToHGlobalAnsi(entry);
        try
        {
            var cpci = new VkComputePipelineCreateInfo
            {
                sType = ST_COMPUTE_PIPELINE_CREATE_INFO,
                stage = new VkPipelineShaderStageCreateInfo { sType = ST_PIPELINE_SHADER_STAGE_CREATE_INFO, stage = SHADER_STAGE_COMPUTE, module = module, pName = name },
                layout = _pipeLayout, basePipelineIndex = -1,
            };
            ulong pipe;
            Check(vkCreateComputePipelines(_device, 0, 1, &cpci, 0, &pipe), $"vkCreateComputePipelines({entry})");
            _pipelines[(module, entry)] = pipe;
            return pipe;
        }
        finally { Marshal.FreeHGlobal(name); }
    }

    void BindBuffers(GpuBuffer? input, GpuBuffer output) => WriteSet(_descSet, [input, output]);

    internal void WriteSet(ulong set, IReadOnlyList<GpuBuffer?> buffers)
    {
        var infos = stackalloc VkDescriptorBufferInfo[Bindings];
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        for (int b = 0; b < Bindings; b++)
        {
            var buf = (b < buffers.Count ? buffers[b] : null) ?? _dummy;
            infos[b] = new VkDescriptorBufferInfo { buffer = buf.Handle, offset = 0, range = buf.Size };
            writes[b] = new VkWriteDescriptorSet { sType = ST_WRITE_DESCRIPTOR_SET, dstSet = set, dstBinding = (uint)b, descriptorCount = 1, descriptorType = DESCRIPTOR_TYPE_STORAGE_BUFFER, pBufferInfo = (nint)(infos + b) };
        }
        vkUpdateDescriptorSets(_device, Bindings, writes, 0, 0);
    }

    /// <summary>One dispatch in a <see cref="RunSequence"/> batch.</summary>
    /// <remarks>With <paramref name="Indirect"/> set, the group count is read on the
    /// GPU from the first three words of that buffer (vkCmdDispatchIndirect), so
    /// earlier steps can decide how much work, if any, later steps do.</remarks>
    public sealed record Step(ulong Pipeline, GpuBuffer?[] Buffers, Cpu.KernelParams Params, uint Groups, GpuBuffer? Indirect = null);

    /// <summary>
    /// Records all steps into one command buffer with a full compute barrier
    /// between consecutive steps, submits once and waits. Returns the GPU time
    /// of the whole batch in microseconds (NaN without timestamps).
    /// With <paramref name="perStepUs"/> (length = steps), a timestamp is also
    /// written after every step and the time of each step is returned there.
    /// </summary>
    public double RunSequence(IReadOnlyList<Step> steps, double[]? perStepUs = null)
    {
        if (steps.Count > MaxSteps) throw new ArgumentOutOfRangeException(nameof(steps));
        Check(vkResetDescriptorPool(_device, _seqPool, 0), "vkResetDescriptorPool");
        var sets = new ulong[steps.Count];
        ulong layout = _setLayout;
        var byBinding = new Dictionary<(ulong, ulong, ulong, ulong), ulong>();
        for (int s = 0; s < steps.Count; s++)
        {
            var b = steps[s].Buffers;
            ulong H(int k) => k < b.Length && b[k] is not null ? b[k]!.Handle : 0;
            var key = (H(0), H(1), H(2), H(3));
            if (!byBinding.TryGetValue(key, out ulong set))
            {
                if (byBinding.Count >= MaxSequenceSteps) throw new ArgumentOutOfRangeException(nameof(steps), "too many distinct bindings");
                var ai = new VkDescriptorSetAllocateInfo { sType = ST_DESCRIPTOR_SET_ALLOCATE_INFO, descriptorPool = _seqPool, descriptorSetCount = 1, pSetLayouts = (nint)(&layout) };
                Check(vkAllocateDescriptorSets(_device, &ai, &set), "vkAllocateDescriptorSets");
                WriteSet(set, b);
                byBinding[key] = set;
            }
            sets[s] = set;
        }
        bool ts = HasTimestamps;
        Check(vkResetCommandBuffer(_cmd, 0), "vkResetCommandBuffer");
        var begin = new VkCommandBufferBeginInfo { sType = ST_COMMAND_BUFFER_BEGIN_INFO, flags = CMD_BUFFER_USAGE_ONE_TIME_SUBMIT };
        Check(vkBeginCommandBuffer(_cmd, &begin), "vkBeginCommandBuffer");
        bool each = ts && perStepUs is not null;
        uint queries = each ? (uint)steps.Count + 2 : 2;
        if (queries > MaxQueries) throw new ArgumentOutOfRangeException(nameof(steps));
        if (ts) vkCmdResetQueryPool(_cmd, _queryPool, 0, queries);
        var barrier = new VkMemoryBarrier { sType = ST_MEMORY_BARRIER, srcAccessMask = ACCESS_SHADER_WRITE | ACCESS_SHADER_READ, dstAccessMask = ACCESS_SHADER_WRITE | ACCESS_SHADER_READ | ACCESS_INDIRECT_COMMAND_READ };
        if (ts) vkCmdWriteTimestamp(_cmd, STAGE_TOP_OF_PIPE, _queryPool, 0);
        for (int s = 0; s < steps.Count; s++)
        {
            if (s > 0) vkCmdPipelineBarrier(_cmd, STAGE_COMPUTE_SHADER, STAGE_COMPUTE_SHADER | STAGE_DRAW_INDIRECT, 0, 1, &barrier, 0, 0, 0, 0);
            var st = steps[s];
            vkCmdBindPipeline(_cmd, PIPELINE_BIND_POINT_COMPUTE, st.Pipeline);
            ulong set = sets[s];
            vkCmdBindDescriptorSets(_cmd, PIPELINE_BIND_POINT_COMPUTE, _pipeLayout, 0, 1, &set, 0, null);
            var pc = st.Params;
            vkCmdPushConstants(_cmd, _pipeLayout, SHADER_STAGE_COMPUTE, 0, 16, &pc);
            if (st.Indirect is null) vkCmdDispatch(_cmd, st.Groups, 1, 1);
            else vkCmdDispatchIndirect(_cmd, st.Indirect.Handle, 0);
            if (each) vkCmdWriteTimestamp(_cmd, STAGE_BOTTOM_OF_PIPE, _queryPool, (uint)s + 2);
        }
        if (ts) vkCmdWriteTimestamp(_cmd, STAGE_BOTTOM_OF_PIPE, _queryPool, 1);
        var toHost = new VkMemoryBarrier { sType = ST_MEMORY_BARRIER, srcAccessMask = ACCESS_SHADER_WRITE, dstAccessMask = ACCESS_HOST_READ };
        vkCmdPipelineBarrier(_cmd, STAGE_COMPUTE_SHADER, STAGE_HOST, 0, 1, &toHost, 0, 0, 0, 0);
        Check(vkEndCommandBuffer(_cmd), "vkEndCommandBuffer");
        nint cmd = _cmd;
        var submit = new VkSubmitInfo { sType = ST_SUBMIT_INFO, commandBufferCount = 1, pCommandBuffers = (nint)(&cmd) };
        Check(vkQueueSubmit(_queue, 1, &submit, 0), "vkQueueSubmit");
        Check(vkQueueWaitIdle(_queue), "vkQueueWaitIdle");
        Submits++;
        if (!ts) return double.NaN;
        var stamps = new ulong[queries];
        fixed (ulong* sp = stamps)
            Check(vkGetQueryPoolResults(_device, _queryPool, 0, queries, (nuint)(queries * 8), sp, 8, QUERY_RESULT_64 | QUERY_RESULT_WAIT), "vkGetQueryPoolResults");
        ulong mask = _timestampBits >= 64 ? ulong.MaxValue : (1UL << (int)_timestampBits) - 1;
        if (each)
            for (int s = 0; s < steps.Count; s++)
                perStepUs![s] = ((stamps[s + 2] - stamps[s == 0 ? 0 : s + 1]) & mask) * Info.TimestampPeriodNs / 1000.0;
        return ((stamps[1] - stamps[0]) & mask) * Info.TimestampPeriodNs / 1000.0;
    }

    /// <summary>
    /// Records <paramref name="repeats"/> dispatches of the same kernel, each
    /// bracketed by timestamps and separated by full compute barriers, submits,
    /// waits, and returns the per-dispatch GPU times in microseconds (empty if
    /// the queue has no timestamps).
    /// </summary>
    public double[] Dispatch(ulong pipeline, GpuBuffer? input, GpuBuffer output, Cpu.KernelParams pc, uint groups, int repeats = 1)
    {
        if (repeats * 2 > MaxQueries) throw new ArgumentOutOfRangeException(nameof(repeats));
        BindBuffers(input, output);
        bool ts = HasTimestamps;
        Check(vkResetCommandBuffer(_cmd, 0), "vkResetCommandBuffer");
        var begin = new VkCommandBufferBeginInfo { sType = ST_COMMAND_BUFFER_BEGIN_INFO, flags = CMD_BUFFER_USAGE_ONE_TIME_SUBMIT };
        Check(vkBeginCommandBuffer(_cmd, &begin), "vkBeginCommandBuffer");
        if (ts) vkCmdResetQueryPool(_cmd, _queryPool, 0, (uint)repeats * 2);
        vkCmdBindPipeline(_cmd, PIPELINE_BIND_POINT_COMPUTE, pipeline);
        ulong set = _descSet;
        vkCmdBindDescriptorSets(_cmd, PIPELINE_BIND_POINT_COMPUTE, _pipeLayout, 0, 1, &set, 0, null);
        vkCmdPushConstants(_cmd, _pipeLayout, SHADER_STAGE_COMPUTE, 0, 16, &pc);
        var barrier = new VkMemoryBarrier { sType = ST_MEMORY_BARRIER, srcAccessMask = ACCESS_SHADER_WRITE | ACCESS_SHADER_READ, dstAccessMask = ACCESS_SHADER_WRITE | ACCESS_SHADER_READ };
        for (int r = 0; r < repeats; r++)
        {
            if (r > 0)
                vkCmdPipelineBarrier(_cmd, STAGE_COMPUTE_SHADER, STAGE_COMPUTE_SHADER, 0, 1, &barrier, 0, 0, 0, 0);
            if (ts) vkCmdWriteTimestamp(_cmd, STAGE_TOP_OF_PIPE, _queryPool, (uint)(2 * r));
            vkCmdDispatch(_cmd, groups, 1, 1);
            if (ts) vkCmdWriteTimestamp(_cmd, STAGE_BOTTOM_OF_PIPE, _queryPool, (uint)(2 * r + 1));
        }
        var toHost = new VkMemoryBarrier { sType = ST_MEMORY_BARRIER, srcAccessMask = ACCESS_SHADER_WRITE, dstAccessMask = ACCESS_HOST_READ };
        vkCmdPipelineBarrier(_cmd, STAGE_COMPUTE_SHADER, STAGE_HOST, 0, 1, &toHost, 0, 0, 0, 0);
        Check(vkEndCommandBuffer(_cmd), "vkEndCommandBuffer");

        nint cmd = _cmd;
        var submit = new VkSubmitInfo { sType = ST_SUBMIT_INFO, commandBufferCount = 1, pCommandBuffers = (nint)(&cmd) };
        Check(vkQueueSubmit(_queue, 1, &submit, 0), "vkQueueSubmit");
        Check(vkQueueWaitIdle(_queue), "vkQueueWaitIdle");
        Submits++;

        if (!ts) return Array.Empty<double>();
        var stamps = new ulong[repeats * 2];
        fixed (ulong* s = stamps)
            Check(vkGetQueryPoolResults(_device, _queryPool, 0, (uint)repeats * 2, (nuint)(stamps.Length * 8), s, 8, QUERY_RESULT_64 | QUERY_RESULT_WAIT), "vkGetQueryPoolResults");
        ulong mask = _timestampBits >= 64 ? ulong.MaxValue : (1UL << (int)_timestampBits) - 1;
        var us = new double[repeats];
        for (int r = 0; r < repeats; r++)
            us[r] = ((stamps[2 * r + 1] - stamps[2 * r]) & mask) * Info.TimestampPeriodNs / 1000.0;
        return us;
    }

    /// <summary>
    /// True after a dispatch timed out (<see cref="DispatchInspection"/>): work may
    /// still be running and writing its buffers, so this device and its buffers
    /// are no longer freed (Dispose leaves them to process exit). Freeing them
    /// while the driver still writes crashes the process (0xC0000005 seen on
    /// lavapipe and AMD). Open a new device after a timeout.
    /// </summary>
    public bool Abandoned { get; private set; }

    public void Dispose()
    {
        if (Abandoned) return;
        vkDeviceWaitIdle(_device);
        foreach (var l in _openLanes.ToArray()) l.Dispose();
        _dummy.Dispose();
        foreach (var p in _pipelines.Values) vkDestroyPipeline(_device, p, 0);
        foreach (var p in _inspectPipes) vkDestroyPipeline(_device, p, 0);
        foreach (var p in _inspectPipeLayouts) vkDestroyPipelineLayout(_device, p, 0);
        foreach (var p in _inspectSetLayouts) vkDestroyDescriptorSetLayout(_device, p, 0);
        foreach (var m in _modules) vkDestroyShaderModule(_device, m, 0);
        vkDestroyQueryPool(_device, _queryPool, 0);
        vkDestroyDescriptorPool(_device, _descPool, 0);
        vkDestroyDescriptorPool(_device, _seqPool, 0);
        vkDestroyPipelineLayout(_device, _pipeLayout, 0);
        vkDestroyDescriptorSetLayout(_device, _setLayout, 0);
        vkDestroyCommandPool(_device, _cmdPool, 0);
        vkDestroyDevice(_device, 0);
    }
}
