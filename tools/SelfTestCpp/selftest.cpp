// bitexact-selftest-cpp: the device self-test of tools/SelfTest in plain C++,
// as one static executable with the SPIR-V embedded (no .NET, no files to
// ship next to it). For every Vulkan device:
//
//   * probe: the DeviceProbe table (fixtures.h, the same 64 entries as the C#
//     self-test), one dispatch, compared bit for bit with the CPU reference
//     that slangc generated from the same Slang code (reference.slang); the
//     CPU reference itself is pinned by the C# digest;
//   * --bench: software function time / hardware instruction time (the same
//     eight pairs and parameters as tools/SelfTest --bench), fBm time, and the
//     depression pipeline on the 1024^2 map (basin-merging fill, breadth-first
//     flat distances, receivers, drainage area), whose outputs are compared
//     with digests of the C# CPU reference.
//
//   bitexact-selftest-cpp [--json <file>] [--md <file>] [--bench]
//
// The summary has the fields of the C# self-test (docs/hardware-report.md);
// it contains no user names, paths, host names or serial numbers.
// Exit code: 0 if at least one hardware device passed the probe, 1 otherwise.
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>

#include <algorithm>
#include <chrono>
#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <ctime>
#include <deque>
#include <map>
#include <string>
#include <vector>

#include "fixtures.h"
#include "spirv_blobs.h"

#ifdef _WIN32
#include <windows.h>
static void* openVulkan() { return (void*)LoadLibraryA("vulkan-1.dll"); }
static void* symbol(void* lib, const char* name) { return (void*)GetProcAddress((HMODULE)lib, name); }
static std::string osName()
{
    typedef LONG(WINAPI * Rtl)(OSVERSIONINFOW*);
    OSVERSIONINFOW v{};
    v.dwOSVersionInfoSize = sizeof v;
    auto f = (Rtl)GetProcAddress(GetModuleHandleA("ntdll.dll"), "RtlGetVersion");
    if (!f || f(&v) != 0) return "Microsoft Windows";
    char b[64];
    std::snprintf(b, sizeof b, "Microsoft Windows %lu.%lu.%lu", v.dwMajorVersion, v.dwMinorVersion, v.dwBuildNumber);
    return b;
}
static void disableImplicitLayers() { _putenv_s("VK_LOADER_LAYERS_DISABLE", "~implicit~"); }
static void setEnv(const char* k, const char* v) { _putenv_s(k, v); }
#else
#include <dlfcn.h>
#include <sys/utsname.h>
static void* openVulkan() { return dlopen("libvulkan.so.1", RTLD_NOW); }
static void* symbol(void* lib, const char* name) { return dlsym(lib, name); }
static std::string osName() { utsname u{}; uname(&u); return std::string(u.sysname) + " " + u.release; }
static void disableImplicitLayers() { setenv("VK_LOADER_LAYERS_DISABLE", "~implicit~", 1); }
static void setEnv(const char* k, const char* v) { setenv(k, v, 1); }
#endif

extern "C" void bx_ref_probe(uint32_t* inp, uint32_t* outp, int32_t n);
extern "C" void bx_ref_detail(uint32_t* inp, uint32_t* outp, int32_t n);

static PFN_vkGetInstanceProcAddr gipa;
#define VKF(name) static PFN_##name name;
#define VK_FUNCS(X) X(vkCreateInstance) X(vkDestroyInstance) X(vkEnumeratePhysicalDevices) \
    X(vkGetPhysicalDeviceProperties) X(vkGetPhysicalDeviceProperties2) X(vkGetPhysicalDeviceFeatures2) \
    X(vkEnumerateDeviceExtensionProperties) X(vkGetPhysicalDeviceQueueFamilyProperties) X(vkGetPhysicalDeviceMemoryProperties) \
    X(vkCreateDevice) X(vkDestroyDevice) X(vkGetDeviceQueue) X(vkCreateBuffer) X(vkDestroyBuffer) \
    X(vkGetBufferMemoryRequirements) X(vkAllocateMemory) X(vkFreeMemory) X(vkBindBufferMemory) X(vkMapMemory) \
    X(vkCreateShaderModule) X(vkDestroyShaderModule) X(vkCreateDescriptorSetLayout) X(vkDestroyDescriptorSetLayout) \
    X(vkCreatePipelineLayout) X(vkDestroyPipelineLayout) X(vkCreateComputePipelines) X(vkDestroyPipeline) \
    X(vkCreateDescriptorPool) X(vkDestroyDescriptorPool) X(vkResetDescriptorPool) X(vkAllocateDescriptorSets) X(vkUpdateDescriptorSets) \
    X(vkCreateCommandPool) X(vkDestroyCommandPool) X(vkAllocateCommandBuffers) X(vkBeginCommandBuffer) \
    X(vkEndCommandBuffer) X(vkCmdBindPipeline) X(vkCmdBindDescriptorSets) X(vkCmdPushConstants) X(vkCmdDispatch) \
    X(vkCmdDispatchIndirect) X(vkCmdPipelineBarrier) X(vkCmdWriteTimestamp) X(vkCmdResetQueryPool) X(vkCmdCopyBuffer) \
    X(vkCreateQueryPool) X(vkDestroyQueryPool) X(vkGetQueryPoolResults) \
    X(vkQueueSubmit) X(vkQueueWaitIdle) X(vkResetCommandBuffer) X(vkDeviceWaitIdle)
VK_FUNCS(VKF)

static std::string fmt(const char* f, ...)
{
    char b[1024];
    va_list a;
    va_start(a, f);
    std::vsnprintf(b, sizeof b, f, a);
    va_end(a);
    return b;
}

static uint64_t fnv(const uint32_t* w, size_t n)
{
    uint64_t h = 0xCBF29CE484222325ull;
    for (size_t i = 0; i < n; i++)
        for (int b = 0; b < 4; b++) { h ^= (w[i] >> (8 * b)) & 0xFFu; h *= 0x100000001B3ull; }
    return h;
}

// ------------------------------------------------------------------ device

struct Buf { VkBuffer b = VK_NULL_HANDLE; VkDeviceMemory m = VK_NULL_HANDLE; void* map = nullptr; VkDeviceSize size = 0; };

struct Step
{
    VkPipeline pipe;
    Buf* b[4];
    uint32_t pc[4];
    uint32_t groups;
    Buf* indirect;
};

struct Dev
{
    VkPhysicalDevice pd{};
    VkDevice dev{};
    VkQueue q{};
    uint32_t family = 0, tsBits = 0;
    float tsPeriod = 0;
    VkPhysicalDeviceMemoryProperties mem{};
    VkDescriptorSetLayout dsl{};
    VkPipelineLayout layout{};
    VkDescriptorPool pool{};
    VkCommandPool cp{};
    VkCommandBuffer cmd{};
    VkQueryPool qp{};
    std::vector<VkShaderModule> mods;
    std::map<const uint32_t*, int> modOf;     // embedded blob -> module index
    std::map<std::pair<int, std::string>, VkPipeline> pipes;
    std::deque<Buf> bufs;
    Buf dummy;
    std::string error;
    // RULES.md §2: the shipped modules also declare DenormPreserve 32 on a device
    // that reports shaderDenormPreserveFloat32 (patched at load, loadShipped).
    bool denormPreserve = false;

    bool fail(const std::string& e) { if (error.empty()) error = e; return false; }
};

static const uint32_t kMaxSets = 1024, kMaxQueries = 64;
#define VKC(x) do { VkResult r_ = (x); if (r_ != VK_SUCCESS) return d.fail(fmt("%s: VkResult %d", #x, (int)r_)); } while (0)

static bool newBuf(Dev& d, Buf& out, VkDeviceSize size, bool host)
{
    VkBufferCreateInfo bci{ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO };
    bci.size = size;
    bci.usage = VK_BUFFER_USAGE_STORAGE_BUFFER_BIT | VK_BUFFER_USAGE_INDIRECT_BUFFER_BIT | VK_BUFFER_USAGE_TRANSFER_SRC_BIT | VK_BUFFER_USAGE_TRANSFER_DST_BIT;
    VKC(vkCreateBuffer(d.dev, &bci, nullptr, &out.b));
    VkMemoryRequirements req;
    vkGetBufferMemoryRequirements(d.dev, out.b, &req);
    VkMemoryPropertyFlags want = host ? VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT : VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT;
    uint32_t type = UINT32_MAX;
    for (int pass = 0; pass < 2 && type == UINT32_MAX; pass++)
        for (uint32_t i = 0; i < d.mem.memoryTypeCount; i++)
        {
            VkMemoryPropertyFlags f = d.mem.memoryTypes[i].propertyFlags;
            bool pref = !host || pass == 1 || (f & VK_MEMORY_PROPERTY_HOST_CACHED_BIT);   // readback: cached first
            if ((req.memoryTypeBits & (1u << i)) && (f & want) == want && pref) { type = i; break; }
        }
    if (type == UINT32_MAX) return d.fail("no suitable memory type");
    VkMemoryAllocateInfo mai{ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO };
    mai.allocationSize = req.size;
    mai.memoryTypeIndex = type;
    VKC(vkAllocateMemory(d.dev, &mai, nullptr, &out.m));
    VKC(vkBindBufferMemory(d.dev, out.b, out.m, 0));
    if (host) VKC(vkMapMemory(d.dev, out.m, 0, VK_WHOLE_SIZE, 0, &out.map));
    out.size = size;
    return true;
}

static Buf* temp(Dev& d, size_t words, bool host = false)
{
    d.bufs.emplace_back();
    Buf& b = d.bufs.back();
    if (!newBuf(d, b, std::max<size_t>(words, 1) * 4, host)) { d.bufs.pop_back(); return nullptr; }
    return &d.bufs.back();
}

static void freeBufs(Dev& d)
{
    for (auto& b : d.bufs) { vkDestroyBuffer(d.dev, b.b, nullptr); vkFreeMemory(d.dev, b.m, nullptr); }
    d.bufs.clear();
}

// fc2: enable VK_KHR_shader_float_controls2 (diagnostic device only).
static bool open(Dev& d, VkPhysicalDevice pd, bool int64Atomics, bool fc2 = false)
{
    d.pd = pd;
    uint32_t nq = 0;
    vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, nullptr);
    std::vector<VkQueueFamilyProperties> qf(nq);
    vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, qf.data());
    d.family = UINT32_MAX;
    for (uint32_t i = 0; i < nq; i++)
        if (qf[i].queueFlags & VK_QUEUE_COMPUTE_BIT) { d.family = i; break; }
    if (d.family == UINT32_MAX) return d.fail("no compute queue");
    d.tsBits = qf[d.family].timestampValidBits;
    VkPhysicalDeviceProperties props;
    vkGetPhysicalDeviceProperties(pd, &props);
    d.tsPeriod = props.limits.timestampPeriod;
    float prio = 1.0f;
    VkDeviceQueueCreateInfo qci{ VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO };
    qci.queueFamilyIndex = d.family;
    qci.queueCount = 1;
    qci.pQueuePriorities = &prio;
    VkPhysicalDeviceVulkan12Features f12{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES };
    VkPhysicalDeviceFeatures2 f2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2 };
    f2.pNext = &f12;
    if (int64Atomics) { f2.features.shaderInt64 = VK_TRUE; f12.shaderBufferInt64Atomics = VK_TRUE; }
    VkPhysicalDeviceShaderFloatControls2FeaturesKHR ffc2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_FLOAT_CONTROLS_2_FEATURES_KHR };
    const char* fc2Ext = VK_KHR_SHADER_FLOAT_CONTROLS_2_EXTENSION_NAME;
    VkDeviceCreateInfo dci{ VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO };
    if (fc2)
    {
        ffc2.shaderFloatControls2 = VK_TRUE;
        f12.pNext = &ffc2;
        dci.enabledExtensionCount = 1;
        dci.ppEnabledExtensionNames = &fc2Ext;
    }
    dci.pNext = &f2;
    dci.queueCreateInfoCount = 1;
    dci.pQueueCreateInfos = &qci;
    VKC(vkCreateDevice(pd, &dci, nullptr, &d.dev));
    vkGetDeviceQueue(d.dev, d.family, 0, &d.q);
    vkGetPhysicalDeviceMemoryProperties(pd, &d.mem);

    VkDescriptorSetLayoutBinding b[4]{};
    for (uint32_t i = 0; i < 4; i++) b[i] = { i, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1, VK_SHADER_STAGE_COMPUTE_BIT, nullptr };
    VkDescriptorSetLayoutCreateInfo dslci{ VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO };
    dslci.bindingCount = 4;
    dslci.pBindings = b;
    VKC(vkCreateDescriptorSetLayout(d.dev, &dslci, nullptr, &d.dsl));
    VkPushConstantRange pcr{ VK_SHADER_STAGE_COMPUTE_BIT, 0, 16 };
    VkPipelineLayoutCreateInfo plci{ VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO };
    plci.setLayoutCount = 1;
    plci.pSetLayouts = &d.dsl;
    plci.pushConstantRangeCount = 1;
    plci.pPushConstantRanges = &pcr;
    VKC(vkCreatePipelineLayout(d.dev, &plci, nullptr, &d.layout));
    VkDescriptorPoolSize ps{ VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 4 * kMaxSets };
    VkDescriptorPoolCreateInfo dpci{ VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO };
    dpci.maxSets = kMaxSets;
    dpci.poolSizeCount = 1;
    dpci.pPoolSizes = &ps;
    VKC(vkCreateDescriptorPool(d.dev, &dpci, nullptr, &d.pool));
    VkCommandPoolCreateInfo cpci{ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO };
    cpci.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
    cpci.queueFamilyIndex = d.family;
    VKC(vkCreateCommandPool(d.dev, &cpci, nullptr, &d.cp));
    VkCommandBufferAllocateInfo cbai{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO };
    cbai.commandPool = d.cp;
    cbai.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
    cbai.commandBufferCount = 1;
    VKC(vkAllocateCommandBuffers(d.dev, &cbai, &d.cmd));
    if (d.tsBits > 0 && d.tsPeriod > 0)
    {
        VkQueryPoolCreateInfo qpci{ VK_STRUCTURE_TYPE_QUERY_POOL_CREATE_INFO };
        qpci.queryType = VK_QUERY_TYPE_TIMESTAMP;
        qpci.queryCount = kMaxQueries;
        VKC(vkCreateQueryPool(d.dev, &qpci, nullptr, &d.qp));
    }
    return newBuf(d, d.dummy, 256, true);
}

static void close(Dev& d)
{
    if (!d.dev) return;
    vkDeviceWaitIdle(d.dev);
    freeBufs(d);
    if (d.dummy.b) { vkDestroyBuffer(d.dev, d.dummy.b, nullptr); vkFreeMemory(d.dev, d.dummy.m, nullptr); }
    for (auto& p : d.pipes) vkDestroyPipeline(d.dev, p.second, nullptr);
    for (auto m : d.mods) vkDestroyShaderModule(d.dev, m, nullptr);
    if (d.qp) vkDestroyQueryPool(d.dev, d.qp, nullptr);
    vkDestroyCommandPool(d.dev, d.cp, nullptr);
    vkDestroyDescriptorPool(d.dev, d.pool, nullptr);
    vkDestroyPipelineLayout(d.dev, d.layout, nullptr);
    vkDestroyDescriptorSetLayout(d.dev, d.dsl, nullptr);
    vkDestroyDevice(d.dev, nullptr);
    d.dev = VK_NULL_HANDLE;
}

static int loadModule(Dev& d, const uint32_t* words, size_t bytes)
{
    auto it = d.modOf.find(words);
    if (it != d.modOf.end()) return it->second;
    VkShaderModuleCreateInfo smci{ VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO };
    smci.codeSize = bytes;
    smci.pCode = words;
    VkShaderModule m;
    if (vkCreateShaderModule(d.dev, &smci, nullptr, &m) != VK_SUCCESS) { d.fail("vkCreateShaderModule failed"); return -1; }
    d.mods.push_back(m);
    return d.modOf[words] = (int)d.mods.size() - 1;
}

// OpCapability DenormPreserve and OpExecutionMode %e DenormPreserve 32 on
// every entry point (the modules already have SPV_KHR_float_controls or are
// SPIR-V 1.4+, because they declare RoundingModeRTE). Empty on bad input.
static std::vector<uint32_t> addDenormPreserve(const uint32_t* w, size_t n)
{
    if (n < 5 || w[0] != 0x07230203u) return {};
    size_t lastCap = 0, lastMode = 0;
    bool hasCap = false;
    std::vector<uint32_t> entries, done;
    for (size_t i = 5; i < n;)
    {
        uint32_t op = w[i] & 0xFFFFu, len = w[i] >> 16;
        if (len == 0 || i + len > n) return {};
        if (op == 17) { lastCap = i + len; hasCap |= w[i + 1] == 4464u; }
        if (op == 15) { entries.push_back(w[i + 2]); lastMode = i + len; }
        if (op == 16 || op == 331) lastMode = i + len;
        if (op == 16 && len >= 4 && w[i + 2] == 4459u && w[i + 3] == 32u) done.push_back(w[i + 1]);
        i += len;
    }
    if (!lastCap || !lastMode || entries.empty()) return {};
    std::vector<uint32_t> out;
    out.reserve(n + 2 + 4 * entries.size());
    for (size_t i = 0; i <= n; i++)
    {
        if (i == lastCap && !hasCap) out.insert(out.end(), { (2u << 16) | 17u, 4464u });
        if (i == lastMode)
            for (uint32_t e : entries)
                if (std::find(done.begin(), done.end(), e) == done.end())
                    out.insert(out.end(), { (4u << 16) | 16u, e, 4459u, 32u });
        if (i < n) out.push_back(w[i]);
    }
    return out;
}

// A shipped module (probe, kernels, depressions): with DenormPreserve where the
// device reports it.
static int loadShipped(Dev& d, const uint32_t* words, size_t bytes)
{
    if (!d.denormPreserve) return loadModule(d, words, bytes);
    auto it = d.modOf.find(words);
    if (it != d.modOf.end()) return it->second;
    std::vector<uint32_t> p = addDenormPreserve(words, bytes / 4);
    if (p.empty()) { d.fail("DenormPreserve patch failed"); return -1; }
    VkShaderModuleCreateInfo smci{ VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO };
    smci.codeSize = p.size() * 4;
    smci.pCode = p.data();
    VkShaderModule m;
    if (vkCreateShaderModule(d.dev, &smci, nullptr, &m) != VK_SUCCESS) { d.fail("vkCreateShaderModule failed"); return -1; }
    d.mods.push_back(m);
    return d.modOf[words] = (int)d.mods.size() - 1;
}

static VkPipeline pipe(Dev& d, int mod, const char* entry)
{
    auto key = std::make_pair(mod, std::string(entry));
    auto it = d.pipes.find(key);
    if (it != d.pipes.end()) return it->second;
    VkComputePipelineCreateInfo cpci{ VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO };
    cpci.stage = { VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, nullptr, 0, VK_SHADER_STAGE_COMPUTE_BIT, d.mods[mod], entry, nullptr };
    cpci.layout = d.layout;
    VkPipeline p = VK_NULL_HANDLE;
    if (vkCreateComputePipelines(d.dev, VK_NULL_HANDLE, 1, &cpci, nullptr, &p) != VK_SUCCESS) d.fail(fmt("pipeline %s failed", entry));
    d.pipes[key] = p;
    return p;
}

static double ticksToUs(const Dev& d, uint64_t a, uint64_t b)
{
    uint64_t mask = d.tsBits >= 64 ? ~0ull : ((1ull << d.tsBits) - 1);
    return double((b - a) & mask) * d.tsPeriod / 1000.0;
}

// Records the steps with a full compute barrier between consecutive ones,
// submits once, waits. With `each`, every step is bracketed by timestamps and
// its time is appended to `each` (otherwise the batch time goes to `gpuUs`).
static bool run(Dev& d, std::vector<Step>& steps, double* gpuUs = nullptr, std::vector<double>* each = nullptr)
{
    if (steps.size() > kMaxSets) return d.fail("too many steps");
    bool ts = d.qp != VK_NULL_HANDLE;
    uint32_t queries = each ? 2 * (uint32_t)steps.size() : 2;
    if (queries > kMaxQueries) return d.fail("too many timestamps");
    VKC(vkResetDescriptorPool(d.dev, d.pool, 0));
    std::vector<VkDescriptorSet> sets(steps.size());
    std::vector<VkDescriptorSetLayout> layouts(steps.size(), d.dsl);
    if (!steps.empty())
    {
        VkDescriptorSetAllocateInfo ai{ VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO };
        ai.descriptorPool = d.pool;
        ai.descriptorSetCount = (uint32_t)steps.size();
        ai.pSetLayouts = layouts.data();
        VKC(vkAllocateDescriptorSets(d.dev, &ai, sets.data()));
    }
    for (size_t s = 0; s < steps.size(); s++)
    {
        VkDescriptorBufferInfo bi[4];
        VkWriteDescriptorSet wr[4]{};
        for (int k = 0; k < 4; k++)
        {
            Buf* b = steps[s].b[k] ? steps[s].b[k] : &d.dummy;
            bi[k] = { b->b, 0, VK_WHOLE_SIZE };
            wr[k].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
            wr[k].dstSet = sets[s];
            wr[k].dstBinding = (uint32_t)k;
            wr[k].descriptorCount = 1;
            wr[k].descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
            wr[k].pBufferInfo = &bi[k];
        }
        vkUpdateDescriptorSets(d.dev, 4, wr, 0, nullptr);
    }
    VKC(vkResetCommandBuffer(d.cmd, 0));
    VkCommandBufferBeginInfo begin{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    begin.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    VKC(vkBeginCommandBuffer(d.cmd, &begin));
    if (ts) vkCmdResetQueryPool(d.cmd, d.qp, 0, queries);
    VkMemoryBarrier mb{ VK_STRUCTURE_TYPE_MEMORY_BARRIER };
    mb.srcAccessMask = VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_SHADER_READ_BIT;
    mb.dstAccessMask = VK_ACCESS_SHADER_WRITE_BIT | VK_ACCESS_SHADER_READ_BIT | VK_ACCESS_INDIRECT_COMMAND_READ_BIT;
    if (ts && !each) vkCmdWriteTimestamp(d.cmd, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, d.qp, 0);
    for (size_t s = 0; s < steps.size(); s++)
    {
        if (s > 0) vkCmdPipelineBarrier(d.cmd, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT | VK_PIPELINE_STAGE_DRAW_INDIRECT_BIT, 0, 1, &mb, 0, nullptr, 0, nullptr);
        const Step& st = steps[s];
        if (ts && each) vkCmdWriteTimestamp(d.cmd, VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, d.qp, 2 * (uint32_t)s);
        vkCmdBindPipeline(d.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, st.pipe);
        vkCmdBindDescriptorSets(d.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, d.layout, 0, 1, &sets[s], 0, nullptr);
        vkCmdPushConstants(d.cmd, d.layout, VK_SHADER_STAGE_COMPUTE_BIT, 0, 16, st.pc);
        if (st.indirect) vkCmdDispatchIndirect(d.cmd, st.indirect->b, 0);
        else vkCmdDispatch(d.cmd, st.groups, 1, 1);
        if (ts && each) vkCmdWriteTimestamp(d.cmd, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, d.qp, 2 * (uint32_t)s + 1);
    }
    if (ts && !each) vkCmdWriteTimestamp(d.cmd, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT, d.qp, 1);
    VkMemoryBarrier toHost{ VK_STRUCTURE_TYPE_MEMORY_BARRIER };
    toHost.srcAccessMask = VK_ACCESS_SHADER_WRITE_BIT;
    toHost.dstAccessMask = VK_ACCESS_HOST_READ_BIT;
    vkCmdPipelineBarrier(d.cmd, VK_PIPELINE_STAGE_COMPUTE_SHADER_BIT, VK_PIPELINE_STAGE_HOST_BIT, 0, 1, &toHost, 0, nullptr, 0, nullptr);
    VKC(vkEndCommandBuffer(d.cmd));
    VkSubmitInfo si{ VK_STRUCTURE_TYPE_SUBMIT_INFO };
    si.commandBufferCount = 1;
    si.pCommandBuffers = &d.cmd;
    VKC(vkQueueSubmit(d.q, 1, &si, VK_NULL_HANDLE));
    VKC(vkQueueWaitIdle(d.q));
    if (ts)
    {
        std::vector<uint64_t> t(queries);
        VKC(vkGetQueryPoolResults(d.dev, d.qp, 0, queries, queries * 8, t.data(), 8, VK_QUERY_RESULT_64_BIT | VK_QUERY_RESULT_WAIT_BIT));
        if (each) for (size_t s = 0; s < steps.size(); s++) each->push_back(ticksToUs(d, t[2 * s], t[2 * s + 1]));
        else if (gpuUs) *gpuUs += ticksToUs(d, t[0], t[1]);
    }
    steps.clear();
    return true;
}

static bool readBack(Dev& d, Buf* src, std::vector<uint32_t>& out, size_t words)
{
    Buf* r = temp(d, words, true);
    if (!r) return false;
    VKC(vkResetCommandBuffer(d.cmd, 0));
    VkCommandBufferBeginInfo begin{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    VKC(vkBeginCommandBuffer(d.cmd, &begin));
    VkBufferCopy c{ 0, 0, words * 4 };
    vkCmdCopyBuffer(d.cmd, src->b, r->b, 1, &c);
    VkMemoryBarrier toHost{ VK_STRUCTURE_TYPE_MEMORY_BARRIER };
    toHost.srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT;
    toHost.dstAccessMask = VK_ACCESS_HOST_READ_BIT;
    vkCmdPipelineBarrier(d.cmd, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_HOST_BIT, 0, 1, &toHost, 0, nullptr, 0, nullptr);
    VKC(vkEndCommandBuffer(d.cmd));
    VkSubmitInfo si{ VK_STRUCTURE_TYPE_SUBMIT_INFO };
    si.commandBufferCount = 1;
    si.pCommandBuffers = &d.cmd;
    VKC(vkQueueSubmit(d.q, 1, &si, VK_NULL_HANDLE));
    VKC(vkQueueWaitIdle(d.q));
    out.assign((uint32_t*)r->map, (uint32_t*)r->map + words);
    return true;
}

static uint32_t* ctlWords(Buf* b) { return (uint32_t*)b->map; }

// ------------------------------------------------------------------ probe

struct Probe { bool ran = false, passed = false; int lanes[4]{}; double ms = 0; std::string reason; std::vector<uint32_t> got; };
static const char* kLaneNames[4] = { "contraction", "fbm", "softmath", "integer" };

static Probe runProbe(Dev& d, const std::vector<uint32_t>& want)
{
    Probe p;
    auto t0 = std::chrono::steady_clock::now();
    int m = loadShipped(d, kSpv_selftest, sizeof kSpv_selftest);
    if (m < 0) { p.reason = d.error; return p; }
    VkPipeline pp = pipe(d, m, "probe");
    Buf* in = temp(d, 64 * 4, true);
    Buf* out = temp(d, 64 * 4, true);
    if (!pp || !in || !out) { p.reason = d.error; return p; }
    std::memcpy(in->map, kProbeInputs, sizeof kProbeInputs);
    for (int i = 0; i < 256; i++) ((uint32_t*)out->map)[i] = 0xDEADBEEFu;
    std::vector<Step> st{ { pp, { in, out, nullptr, nullptr }, { 64, 0, 0, 0 }, 1, nullptr } };
    if (!run(d, st)) { p.reason = d.error; return p; }
    p.got.assign((uint32_t*)out->map, (uint32_t*)out->map + 256);
    for (int i = 0; i < 256; i++)
        if (p.got[i] != want[i]) p.lanes[i % 4]++;
    p.ms = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();
    p.ran = true;
    int bad = p.lanes[0] + p.lanes[1] + p.lanes[2] + p.lanes[3];
    p.passed = bad == 0;
    if (bad == 0) p.reason = "all outputs bit-identical to CPU";
    else
        for (int k = 0; k < 4; k++)
            if (p.lanes[k]) p.reason += (p.reason.empty() ? "" : ", ") + fmt("%s: %d/64 differ", kLaneNames[k], p.lanes[k]);
    return p;
}

// ------------------------------------------------------------------ bench

struct Ratio { const char* name; const char* soft; const char* hw; double value; };

static bool bench(Dev& d, std::vector<Ratio>& ratios, double& fbmUs)
{
    int m = loadShipped(d, kSpv_kernels, sizeof kSpv_kernels);
    if (m < 0) return false;
    const uint32_t n = 1u << 20, groups = n / 64;
    Buf* outb = temp(d, (size_t)n * 4);
    if (!outb) return false;
    auto time = [&](const char* k, uint32_t iters) -> double {
        VkPipeline p = pipe(d, m, k);
        std::vector<Step> st;
        for (int r = 0; r < 2; r++) st.push_back({ p, { nullptr, outb, nullptr, nullptr }, { n, iters, 7, 0 }, groups, nullptr });
        run(d, st);
        std::vector<double> us;
        for (int r = 0; r < 15; r++) st.push_back({ p, { nullptr, outb, nullptr, nullptr }, { n, iters, 7, 0 }, groups, nullptr });
        run(d, st, nullptr, &us);
        std::sort(us.begin(), us.end());
        return us.empty() ? 0 : us[us.size() / 2];
    };
    for (int w = 0; w < 10; w++) fbmUs = time("b_fbm", 8);
    // Median of three interleaved rounds, so a clock change during one pair
    // does not decide the ratio (one round of the same pair is what the C#
    // self-test reports).
    for (auto& r : ratios)
    {
        double v[3];
        for (int k = 0; k < 3; k++) v[k] = time(r.soft, 64) / time(r.hw, 64);
        std::sort(v, v + 3);
        r.value = v[1];
    }
    return d.error.empty();
}

// ------------------------------------------------------------------ depressions 1024^2

struct DepResult
{
    bool ran = false;
    std::string skipped;
    bool heights = false, filled = false, flatDist = false, receiver = false, area = false;
    double gpuMs = 0, wallMs = 0;
    int boruvkaRounds = 0, submissions = 0;
};

static DepResult depressions(Dev& d)
{
    DepResult res;
    const int log2W = 10, n = 1 << (2 * log2W), N = n + 1, WG = 256;
    auto groups = [&](int64_t c) { return (uint32_t)((c + WG - 1) / WG); };
    int prim = loadShipped(d, kSpv_primitives, sizeof kSpv_primitives);
    int terr = loadShipped(d, kSpv_terrain, sizeof kSpv_terrain);
    int bas = loadShipped(d, kSpv_basins, sizeof kSpv_basins);
    if (prim < 0 || terr < 0 || bas < 0) { res.skipped = d.error; return res; }
    auto P = [&](const char* e) { return pipe(d, prim, e); };
    auto T = [&](const char* e) { return pipe(d, terr, e); };
    auto B = [&](const char* e) { return pipe(d, bas, e); };
    double gpuUs = 0;
    auto t0 = std::chrono::steady_clock::now();
    std::vector<Step> st;
    auto go = [&]() { res.submissions++; return run(d, st, &gpuUs); };
    const uint32_t g = groups(n), gN = groups(N);
    const uint32_t pcMap[4] = { (uint32_t)n, 8, 0xF10Au, (uint32_t)log2W };
    const uint32_t pc[4] = { (uint32_t)n, 0, 0, (uint32_t)log2W };
    const uint32_t pc0[4] = { (uint32_t)n, 0, 0, 0 };
    auto S = [&](VkPipeline p, Buf* a, Buf* b, Buf* c, Buf* e, const uint32_t* q, uint32_t gr, Buf* ind = nullptr) {
        st.push_back({ p, { a, b, c, e }, { q[0], q[1], q[2], q[3] }, gr, ind });
    };
    auto fill = [&](Buf* dst, uint32_t words, uint32_t value) {
        const uint32_t q[4] = { words, 0, value, 0 };
        S(T("t_fill"), nullptr, dst, nullptr, nullptr, q, groups(words));
    };
    Buf* ctl = temp(d, 8, true);
    Buf *h = temp(d, n), *hk = temp(d, n), *W = temp(d, n);
    if (!ctl || !h || !hk || !W) { res.skipped = d.error; return res; }
    S(P("f_height"), h, nullptr, nullptr, nullptr, pcMap, g);
    S(T("t_init"), h, hk, W, nullptr, pcMap, g);
    if (!go()) { res.skipped = d.error; return res; }

    // Basin merging (Borůvka on the basin graph), as Depressions.FillBasins.
    Buf *rA = temp(d, n), *rB = temp(d, n), *cb = temp(d, n), *bs = temp(d, 2 * (size_t)N), *cc = temp(d, 2 * (size_t)n),
        *sl = temp(d, 2 * (size_t)N), *pA = temp(d, 3 * (size_t)N), *pB = temp(d, 2 * (size_t)N);
    if (!pB) { res.skipped = d.error; return res; }
    S(B("bn_rcv"), hk, rA, nullptr, nullptr, pc, g);
    if (!go()) { res.skipped = d.error; return res; }
    for (;;)   // receivers to their roots
    {
        ctlWords(ctl)[3] = 0;
        for (int k = 0; k < 4; k++) { S(T("t_jump_self"), rA, rB, nullptr, ctl, pc0, g); std::swap(rA, rB); }
        if (!go()) { res.skipped = d.error; return res; }
        if (ctlWords(ctl)[3] == 0) break;
    }
    S(B("bn_label"), rA, cb, bs, nullptr, pc, gN);
    for (;;)
    {
        ctlWords(ctl)[3] = 0;
        S(B("bn_cache"), cb, bs, cc, sl, pc, gN);
        S(B("bn_edges"), hk, cc, nullptr, sl, pc, g);
        S(B("bn_hook"), sl, cc, pA, ctl, pc, gN);
        if (!go()) { res.skipped = d.error; return res; }
        if (ctlWords(ctl)[3] == 0) break;
        res.boruvkaRounds++;
        Buf *cur = pB, *other = pA;
        S(B("bn_mutual"), pA, pB, nullptr, nullptr, pc, gN);
        for (;;)
        {
            ctlWords(ctl)[3] = 0;
            for (int k = 0; k < 4; k++) { S(B("bn_jump"), cur, other, nullptr, ctl, pc, gN); std::swap(cur, other); }
            if (!go()) { res.skipped = d.error; return res; }
            if (ctlWords(ctl)[3] == 0) break;
        }
        S(B("bn_update"), cur, bs, nullptr, nullptr, pc, gN);
        if (res.boruvkaRounds > 64) { res.skipped = "basin merging did not finish"; return res; }
    }
    S(B("bn_final"), hk, cb, bs, W, pc, g);

    // Flat distances by breadth-first search (Depressions.DistFrontier).
    Buf *dist = temp(d, n), *lab = temp(d, n), *fcur = temp(d, n + 4), *fnxt = temp(d, n + 4), *fctl = temp(d, 8, true);
    if (!fctl) { res.skipped = d.error; return res; }
    S(T("t_flat_init"), W, dist, lab, nullptr, pcMap, g);
    fill(fcur, 1, 0);
    S(B("fd_init"), W, dist, fcur, nullptr, pc, g);
    for (int level = 0;;)
    {
        for (int k = 0; k < 64; k++)
        {
            S(B("fd_args"), nullptr, fnxt, fcur, fctl, pc, 1);
            const uint32_t q[4] = { (uint32_t)n, 0, (uint32_t)level, (uint32_t)log2W };
            S(B("fd_expand"), W, dist, fcur, fnxt, q, 0, fctl);
            std::swap(fcur, fnxt);
            level++;
        }
        S(B("fd_args"), nullptr, fnxt, fcur, fctl, pc, 1);
        if (!go()) { res.skipped = d.error; return res; }
        if (ctlWords(fctl)[0] == 0) break;
        if (level > n) { res.skipped = "breadth-first search did not finish"; return res; }
    }

    // Receivers and drainage area (Depressions.Accumulate).
    Buf *rcv = temp(d, n), *ex = temp(d, n), *aA = temp(d, n), *aB = temp(d, n), *sA = temp(d, n), *sB = temp(d, n),
        *area = temp(d, n), *actl = temp(d, 8, true);
    if (!actl) { res.skipped = d.error; return res; }
    S(T("t_receiver"), W, dist, rcv, ex, pcMap, g);
    if (!go()) { res.skipped = d.error; return res; }
    const uint32_t c0[8] = { g, 1, 1, 0, 0, 0, 0, 0 };
    std::memcpy(actl->map, c0, sizeof c0);
    S(P("f_copy"), rcv, aA, nullptr, nullptr, pc0, g);
    fill(sA, n, 1);
    Buf *s0 = sA, *s1 = sB;
    for (int64_t reach = 1; reach < n; reach <<= 1)
    {
        S(P("f_copy"), sA, sB, nullptr, nullptr, pc0, g, actl);
        S(P("f_accum"), aA, sA, sB, nullptr, pc0, g, actl);
        S(P("f_jump_flag"), aA, aB, nullptr, actl, pc0, g, actl);
        S(P("f_ctl"), nullptr, nullptr, nullptr, actl, pc0, 1);
        std::swap(sA, sB);
        std::swap(aA, aB);
    }
    S(P("f_pick"), s0, s1, area, actl, pc0, g);
    if (!go()) { res.skipped = d.error; return res; }
    res.gpuMs = gpuUs / 1000;
    res.wallMs = std::chrono::duration<double, std::milli>(std::chrono::steady_clock::now() - t0).count();

    std::vector<uint32_t> v;
    if (!readBack(d, h, v, n)) { res.skipped = d.error; return res; }
    res.heights = fnv(v.data(), n) == kDepHeights;
    readBack(d, W, v, n); res.filled = fnv(v.data(), n) == kDepFilled;
    readBack(d, dist, v, n); res.flatDist = fnv(v.data(), n) == kDepFlatDist;
    readBack(d, rcv, v, n); res.receiver = fnv(v.data(), n) == kDepReceiver;
    readBack(d, area, v, n); res.area = fnv(v.data(), n) == kDepArea;
    res.ran = d.error.empty();
    if (!res.ran) res.skipped = d.error;
    return res;
}

// ------------------------------------------------------------------ diagnostics
// detail.slang: the probe split into its parts (kDetailWords words per probe
// entry, names below), compiled and patched several ways. A failing device
// report then names the function, the input and both results, and shows
// whether an explicit float-controls mode, another SPIR-V emitter or no
// optimisation changes the outcome. Not part of the verdict.

static const int kDetailWords = 176, kNoiseFirst = 20, kNoiseWords = 22, kSinFirst = 152, kExpFirst = 159, kInfoFirst = 163, kFixFirst = 168;

static std::string detailName(int k)
{
    static const char* base[20] = { "a*b+c", "fbm3(a,b,c,w,6)", "softDivBits(x,y)", "softSqrtBits(y)", "softSin(c)", "softExp2(a*0.25)",
                                    "softDivFastBits(y,x)", "softSqrtFastBits(z)", "floorMod(int(w),7)", "float(int(w))", "gradNoise3Q",
                                    "fbm octave 0 gradNoise3", "fbm octave 1 gradNoise3", "fbm octave 2 gradNoise3", "fbm octave 3 gradNoise3",
                                    "fbm octave 4 gradNoise3", "fbm octave 5 gradNoise3", "fbm sum (octave loop)", "a*0.25", "floor(c)" };
    static const char* noise[22] = { "floor(x)", "floor(y)", "floor(z)", "int(floor(x))", "int(floor(y))", "int(floor(z))", "dx=x-floor(x)",
                                     "dy", "dz", "u=fade5(dx)", "v=fade5(dy)", "w=fade5(dz)", "n000=grad3", "n100", "n010", "n110", "n001",
                                     "n101", "n011", "n111", "a=lerp(lerp(n000,n100,u),lerp(n010,n110,u),v)", "b=lerp(..z+1..)" };
    static const char* sinp[7] = { "softSin n=floor(x*2/pi+0.5)", "softSin r (Cody-Waite)", "softSin n mod 4", "softSin quadrant", "softSin z=r*r",
                                   "softSin sin polynomial", "softSin cos polynomial" };
    static const char* expp[4] = { "softExp2 n=floor(x+0.5)", "softExp2 f=x-n", "softExp2 polynomial", "softExp2 exponent field" };
    static const char* info[5] = { "info: softDivFast path", "info: softSqrtFast path", "info: hardware div estimate",
                                   "info: hardware sqrt estimate", "info: hardware sqrt(z)" };
    if (k < kNoiseFirst) return base[k];
    if (k < kSinFirst) return fmt("octave %d %s", (k - kNoiseFirst) / kNoiseWords, noise[(k - kNoiseFirst) % kNoiseWords]);
    if (k < kExpFirst) return sinp[k - kSinFirst];
    if (k < kInfoFirst) return expp[k - kExpFirst];
    if (k < kInfoFirst + 5) return info[k - kInfoFirst];
    static const char* fix[8] = { "fix 1 softSin (select barrier, last products)", "fix 1 softExp2 (select barrier, last product)",
                                  "fix 2 softSin (min barrier, last products)", "fix 2 softExp2 (min barrier, last product)",
                                  "fix 3 softSin (select barrier, every product)", "fix 3 softExp2 (select barrier, every product)",
                                  "fix 1 softmath lane", "fix 3 softmath lane" };
    if (k >= kFixFirst && k < kFixFirst + 8) return fix[k - kFixFirst];
    return "unused";
}

// SPIR-V patches: more float-controls execution modes on every entry point
// (RoundingModeRTE itself is added at build time, scripts/Add-SpirvRte.ps1).
enum : unsigned { P_SZINP = 2, P_FASTMATH_NONE = 4 };

static std::vector<uint32_t> patchSpv(const uint32_t* w, size_t n, unsigned flags)
{
    if (n < 5 || w[0] != 0x07230203u) return {};
    uint32_t bound = w[3], f32 = 0, u32 = 0, zero = 0;
    size_t lastCap = 0, lastExt = 0, lastMode = 0, afterInt = 0;
    std::vector<uint32_t> entries;
    for (size_t i = 5; i < n;)
    {
        uint32_t op = w[i] & 0xFFFFu, len = w[i] >> 16;
        if (len == 0 || i + len > n) return {};
        if (op == 17) lastCap = i + len;                                   // OpCapability
        if (op == 10) lastExt = i + len;                                   // OpExtension
        if (op == 15) { entries.push_back(w[i + 2]); lastMode = i + len; } // OpEntryPoint
        if (op == 16 || op == 331) lastMode = i + len;                     // OpExecutionMode(Id)
        if (op == 22 && len >= 3 && w[i + 2] == 32) f32 = w[i + 1];        // OpTypeFloat 32
        if (op == 21 && len == 4 && w[i + 2] == 32 && w[i + 3] == 0 && !u32) { u32 = w[i + 1]; afterInt = i + len; }
        if (op == 43 && len == 4 && u32 && w[i + 1] == u32 && w[i + 3] == 0 && !zero) zero = w[i + 2];
        i += len;
    }
    if (!lastCap || !lastMode || entries.empty()) return {};
    std::map<size_t, std::vector<uint32_t>> ins;
    auto cap = [&](uint32_t c) { ins[lastCap].insert(ins[lastCap].end(), { (2u << 16) | 17u, c }); };
    if (flags & P_SZINP) cap(4466);                                        // SignedZeroInfNanPreserve
    if (flags & P_FASTMATH_NONE)
    {
        if (!f32 || !u32) return {};
        cap(6029);                                                         // FloatControls2
        const char ext[24] = "SPV_KHR_float_controls2";
        std::vector<uint32_t> e{ (7u << 16) | 10u, 0, 0, 0, 0, 0, 0 };
        std::memcpy(&e[1], ext, 24);
        auto& at = ins[lastExt ? lastExt : lastCap];
        at.insert(at.end(), e.begin(), e.end());
        if (!zero) { zero = bound++; ins[afterInt].insert(ins[afterInt].end(), { (4u << 16) | 43u, u32, zero, 0u }); }
    }
    for (uint32_t ep : entries)
    {
        auto& at = ins[lastMode];
        if (flags & P_SZINP) at.insert(at.end(), { (4u << 16) | 16u, ep, 4461u, 32u });
        if (flags & P_FASTMATH_NONE) at.insert(at.end(), { (5u << 16) | 331u, ep, 6028u, f32, zero }); // FPFastMathDefault f32 None
    }
    // SPV_KHR_float_controls2 does not allow NoContraction together with
    // FPFastMathDefault: each NoContraction becomes FPFastMathMode None.
    std::vector<uint32_t> out(w, w + 5);
    for (size_t i = 5; i <= n;)
    {
        auto it = ins.find(i);
        if (it != ins.end()) out.insert(out.end(), it->second.begin(), it->second.end());
        if (i == n) break;
        uint32_t op = w[i] & 0xFFFFu, len = w[i] >> 16;
        if ((flags & P_FASTMATH_NONE) && op == 71 && len == 3 && w[i + 2] == 42)    // OpDecorate %x NoContraction
            out.insert(out.end(), { (4u << 16) | 71u, w[i + 1], 40u, 0u });          // OpDecorate %x FPFastMathMode None
        else
            out.insert(out.end(), w + i, w + i + len);
        i += len;
    }
    out[3] = bound;
    return out;
}

enum : unsigned { N_DP = 1, N_FTZ = 2, N_RTE = 4, N_SZ = 8, N_FC2 = 16 };
struct Variant
{
    const char* name;
    const char* what;
    const uint32_t* probe; size_t probeBytes;
    const uint32_t* detail; size_t detailBytes;
    unsigned patch, needs;
    bool control;   // contraction allowed on purpose: shows what fusing changes
};
#define BLOB(x) kSpv_##x, sizeof kSpv_##x
static const Variant kVariants[] = {
    { "precise", "slangc -fp-mode precise (NoContraction) + RoundingModeRTE 32 (as shipped up to v3; v4 also declares DenormPreserve 32 where reported)", BLOB(d_precise), BLOB(d_precise), 0, N_RTE, false },
    { "no-float-controls", "as shipped up to v2: NoContraction, no float-controls execution mode", BLOB(d_norte), BLOB(d_norte), 0, 0, false },
    { "denorm-preserve-only", "NoContraction + DenormPreserve 32, no RoundingModeRTE", BLOB(d_preserve_norte), BLOB(d_preserve_norte), 0, N_DP, false },
    { "denorm-preserve", "+ DenormPreserve 32 (-denorm-mode-fp32 preserve)", BLOB(d_preserve), BLOB(d_preserve), 0, N_DP | N_RTE, false },
    { "denorm-ftz", "+ DenormFlushToZero 32 (-denorm-mode-fp32 ftz)", BLOB(d_ftz), BLOB(d_ftz), 0, N_FTZ | N_RTE, false },
    { "all-float-controls", "+ DenormPreserve, SignedZeroInfNanPreserve 32", BLOB(d_preserve), BLOB(d_preserve), P_SZINP, N_DP | N_RTE | N_SZ, false },
    { "fastmath-none", "float_controls2: FPFastMathDefault 32 None, and FPFastMathMode None in place of every NoContraction", BLOB(d_precise), BLOB(d_precise), P_FASTMATH_NONE, N_FC2 | N_RTE, false },
    { "inline-estimates", "hardware estimates inlined (as in the library kernels; no -DBX_AUDIT)", BLOB(d_inline), BLOB(d_inline), 0, N_RTE, false },
    { "O0", "slangc -O0 (no slangc optimisation)", BLOB(d_o0), BLOB(d_o0), 0, N_RTE, false },
    { "via-glsl", "control: slangc -emit-spirv-via-glsl (glslang back end, SPIR-V 1.0); its SPIR-V has no NoContraction, so fusing shows here", BLOB(d_glsl_probe), BLOB(d_glsl_detail), 0, 0, true },
    { "contraction-allowed", "control: -fp-mode default (no NoContraction, no float controls); differences are expected where the driver fuses", BLOB(d_default), BLOB(d_default), 0, 0, true },
};

struct Mismatch { int entry, part; uint32_t gpu, cpu; };
struct VariantResult
{
    const Variant* v = nullptr;
    bool ran = false;
    std::string reason;
    int lanes[4]{};            // probe kernel of this compilation, per lane
    int detailParts = 0;       // differing parts of the library code (informational words and fix candidates excluded)
    int fixDiffs[8]{};         // per fix-candidate word: entries that differ
    std::vector<Mismatch> mis; // the first kMaxListed
    int infoPathDiffs = 0, infoEstimateDiffs = 0;
    uint32_t estMaxUlp[3]{};   // div estimate, sqrt estimate, sqrt(z): largest distance to the CPU in ulps
};
static const size_t kMaxListed = 160;

static uint32_t ulpDist(uint32_t a, uint32_t b)
{
    auto key = [](uint32_t x) { return (x & 0x80000000u) ? 0x80000000u - (x & 0x7FFFFFFFu) : 0x80000000u + x; };
    uint32_t ka = key(a), kb = key(b);
    return ka > kb ? ka - kb : kb - ka;
}

static VariantResult runVariant(Dev& d, const Variant& v, unsigned have, const std::vector<uint32_t>& wantProbe,
                                const std::vector<uint32_t>& wantDetail, std::deque<std::vector<uint32_t>>& keep)
{
    VariantResult r;
    r.v = &v;
    if ((v.needs & have) != v.needs)
    {
        std::string miss;
        const char* names[5] = { "shaderDenormPreserveFloat32", "shaderDenormFlushToZeroFloat32", "shaderRoundingModeRTEFloat32",
                                 "shaderSignedZeroInfNanPreserveFloat32", "shaderFloatControls2" };
        for (int b = 0; b < 5; b++)
            if ((v.needs & (1u << b)) && !(have & (1u << b))) miss += (miss.empty() ? "" : ", ") + std::string(names[b]);
        r.reason = "not supported by the device (" + miss + ")";
        return r;
    }
    d.error.clear();
    auto module = [&](const uint32_t* w, size_t bytes) -> int {
        if (!v.patch) return loadModule(d, w, bytes);
        keep.push_back(patchSpv(w, bytes / 4, v.patch));
        if (keep.back().empty()) { d.fail("SPIR-V patch failed"); return -1; }
        return loadModule(d, keep.back().data(), keep.back().size() * 4);
    };
    int mp = module(v.probe, v.probeBytes);
    int md = v.detail == v.probe ? mp : module(v.detail, v.detailBytes);
    if (mp < 0 || md < 0) { r.reason = d.error; return r; }
    VkPipeline pp = pipe(d, mp, "probe"), pd = pipe(d, md, "detail");
    Buf* in = temp(d, 64 * 4, true);
    Buf* out = temp(d, 64 * 4, true);
    Buf* det = temp(d, 64 * kDetailWords, true);
    if (!pp || !pd || !in || !out || !det) { r.reason = d.error.empty() ? "pipeline creation failed" : d.error; return r; }
    std::memcpy(in->map, kProbeInputs, sizeof kProbeInputs);
    for (int i = 0; i < 256; i++) ((uint32_t*)out->map)[i] = 0xDEADBEEFu;
    for (int i = 0; i < 64 * kDetailWords; i++) ((uint32_t*)det->map)[i] = 0xDEADBEEFu;
    std::vector<Step> st{ { pp, { in, out, nullptr, nullptr }, { 64, 0, 0, 0 }, 1, nullptr },
                          { pd, { in, nullptr, det, nullptr }, { 64, 0, 0, 0 }, 1, nullptr } };
    if (!run(d, st)) { r.reason = d.error; return r; }
    const uint32_t* po = (const uint32_t*)out->map;
    const uint32_t* dv = (const uint32_t*)det->map;
    for (int i = 0; i < 256; i++)
        if (po[i] != wantProbe[i]) r.lanes[i % 4]++;
    for (int e = 0; e < 64; e++)
        for (int k = 0; k < kDetailWords; k++)
        {
            uint32_t g = dv[e * kDetailWords + k], c = wantDetail[e * kDetailWords + k];
            if (k >= kFixFirst)
            {
                if (g != c)
                {
                    r.fixDiffs[k - kFixFirst]++;
                    if (r.mis.size() < kMaxListed) r.mis.push_back({ e, k, g, c });
                }
                continue;
            }
            if (k >= kInfoFirst)
            {
                if (k < kInfoFirst + 2) r.infoPathDiffs += g != c;
                else if (k < kInfoFirst + 5)
                {
                    r.infoEstimateDiffs += g != c;
                    auto nan = [](uint32_t x) { return (x & 0x7FFFFFFFu) > 0x7F800000u; };
                    if (!nan(g) && !nan(c)) r.estMaxUlp[k - kInfoFirst - 2] = std::max(r.estMaxUlp[k - kInfoFirst - 2], ulpDist(g, c));
                }
                continue;
            }
            if (g == c) continue;
            r.detailParts++;
            if (r.mis.size() < kMaxListed) r.mis.push_back({ e, k, g, c });
        }
    r.ran = true;
    return r;
}

static std::string laneText(const int* lanes)
{
    std::string s;
    for (int k = 0; k < 4; k++)
        if (lanes[k]) s += (s.empty() ? "" : ", ") + fmt("%s %d/64", kLaneNames[k], lanes[k]);
    return s.empty() ? "probe identical" : "probe differs: " + s;
}

// ------------------------------------------------------------------ summary

static std::string jsonStr(const std::string& s)
{
    std::string o = "\"";
    for (unsigned char c : s)
    {
        if (c == '"' || c == '\\') { o += '\\'; o += (char)c; }
        else if (c < 0x20) o += fmt("\\u%04x", c);
        else o += (char)c;
    }
    return o + "\"";
}
static const char* jb(bool b) { return b ? "true" : "false"; }
static std::string ver(uint32_t v) { return fmt("%u.%u.%u", VK_API_VERSION_MAJOR(v), VK_API_VERSION_MINOR(v), VK_API_VERSION_PATCH(v)); }
static std::string trimTo(const std::string& s, size_t n) { return s.size() <= n ? s : s.substr(0, n - 1) + "~"; }
static std::string hex8(uint32_t v) { return fmt("\"%08X\"", v); }
static std::string inputBits(int e)
{
    return "[" + hex8(kProbeInputs[4 * e]) + ", " + hex8(kProbeInputs[4 * e + 1]) + ", " + hex8(kProbeInputs[4 * e + 2]) + ", " + hex8(kProbeInputs[4 * e + 3]) + "]";
}

struct Row
{
    int index;
    std::string name, vendor, type, driverName, driverInfo, driverVersion, api, conformance, verdict;
    uint32_t vendorId, deviceId, denormIndep;
    bool dp, ftz, rte, szinp, fma, int64, atom64, fc2;
    uint32_t driverId;
    uint8_t devUuid[16], drvUuid[16];
    int duplicateOf = -1, sameGpuAs = -1;   // earlier entry with the same device and driver UUID / the same device UUID only
    Probe probe;
    bool diagRan = false;
    std::string diagSkipped;
    std::vector<VariantResult> variants;
    bool benched = false;
    std::vector<Ratio> ratios;
    double fbmUs = 0;
    DepResult dep;
};

int main(int argc, char** argv)
{
    const char *jsonPath = nullptr, *mdPath = nullptr;
    bool doBench = false, doDiag = true, keepCache = false;
    for (int i = 1; i < argc; i++)
    {
        if (!std::strcmp(argv[i], "--bench")) doBench = true;
        else if (!std::strcmp(argv[i], "--no-diag")) doDiag = false;
        else if (!std::strcmp(argv[i], "--keep-driver-cache")) keepCache = true;
        else if (!std::strcmp(argv[i], "--dump-spirv") && i + 1 < argc)
        {
            // Development aid: write the diagnostic modules as the devices get them (for spirv-val).
            std::string dir = argv[++i];
            for (const Variant& v : kVariants)
                for (int e = 0; e < 2; e++)
                {
                    const uint32_t* w = e ? v.detail : v.probe;
                    size_t bytes = e ? v.detailBytes : v.probeBytes;
                    if (e && w == v.probe) continue;
                    std::vector<uint32_t> out = v.patch ? patchSpv(w, bytes / 4, v.patch) : std::vector<uint32_t>(w, w + bytes / 4);
                    std::string f = dir + "/" + v.name + (e ? ".detail" : "") + ".spv";
                    if (FILE* fp = std::fopen(f.c_str(), "wb")) { std::fwrite(out.data(), 4, out.size(), fp); std::fclose(fp); }
                }
            return 0;
        }
        else if (!std::strcmp(argv[i], "--json") && i + 1 < argc) jsonPath = argv[++i];
        else if (!std::strcmp(argv[i], "--md") && i + 1 < argc) mdPath = argv[++i];
        else { std::printf("usage: bitexact-selftest-cpp [--json <file>] [--md <file>] [--bench] [--no-diag] [--keep-driver-cache]\n"); return 2; }
    }

    // CPU reference (generated from the same Slang by slangc), pinned by the C# digest.
    std::vector<uint32_t> in(kProbeInputs, kProbeInputs + 256), want(256);
    bx_ref_probe(in.data(), want.data(), 64);
    uint64_t digest = fnv(want.data(), 256);
    bool cpuOk = digest == kProbeDigest;
    std::vector<uint32_t> wantDetail(64 * kDetailWords);
    bx_ref_detail(in.data(), wantDetail.data(), 64);
    for (int e = 0; e < 64; e++)    // the parts must reproduce the probe's fBm
    {
        const uint32_t* w = &wantDetail[e * kDetailWords];
        cpuOk &= w[1] == want[4 * e + 1] && w[17] == want[4 * e + 1];
        for (int m = 0; m < 3; m++) cpuOk &= w[kFixFirst + 2 * m] == w[4] && w[kFixFirst + 2 * m + 1] == w[5];
        cpuOk &= w[kFixFirst + 6] == want[4 * e + 2] && w[kFixFirst + 7] == want[4 * e + 2];
    }
    std::printf("CPU reference: %s\n", cpuOk ? "OK" : fmt("BROKEN (digest 0x%016llX; was it compiled with contraction?)", (unsigned long long)digest).c_str());
    std::printf("SPIR-V: selftest.precise.spv (embedded, FNV-1a 0x%016llX)\n\n", (unsigned long long)fnv(kSpv_selftest, sizeof kSpv_selftest / 4));

    disableImplicitLayers();
    // Every run compiles fresh shader variants that nothing reads back: keep
    // them out of the drivers' disk caches. NVIDIA: a cache path that does not
    // exist disables it (__GL_SHADER_DISK_CACHE=0 is the Linux switch); Mesa:
    // MESA_SHADER_CACHE_DISABLE. AMD's Windows driver has no known switch.
    if (!keepCache)
    {
        setEnv("__GL_SHADER_DISK_CACHE_PATH", "no-driver-shader-cache-not-created/x");
        setEnv("__GL_SHADER_DISK_CACHE", "0");
        setEnv("MESA_SHADER_CACHE_DISABLE", "true");
    }
    void* lib = openVulkan();
    if (!lib) { std::printf("No Vulkan loader: install a Vulkan driver.\n"); return 2; }
    gipa = (PFN_vkGetInstanceProcAddr)symbol(lib, "vkGetInstanceProcAddr");
    vkCreateInstance = (PFN_vkCreateInstance)gipa(nullptr, "vkCreateInstance");
    VkApplicationInfo app{ VK_STRUCTURE_TYPE_APPLICATION_INFO };
    app.pApplicationName = "bitexact-selftest-cpp";
    app.apiVersion = VK_API_VERSION_1_3;
    VkInstanceCreateInfo ici{ VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO };
    ici.pApplicationInfo = &app;
    VkInstance inst;
    if (vkCreateInstance(&ici, nullptr, &inst) != VK_SUCCESS) { std::printf("vkCreateInstance failed: no Vulkan 1.3 driver?\n"); return 2; }
#define VKL(name) name = (PFN_##name)gipa(inst, #name);
    VK_FUNCS(VKL)

    uint32_t nd = 0;
    vkEnumeratePhysicalDevices(inst, &nd, nullptr);
    std::vector<VkPhysicalDevice> pds(nd);
    vkEnumeratePhysicalDevices(inst, &nd, pds.data());
    std::printf("%-2s %-36s %-10s %-22s %-8s %-10s verdict\n", "#", "device", "type", "driver", "api", "denormals");
    std::vector<Row> rows;
    int trusted = 0;
    for (uint32_t i = 0; i < nd; i++)
    {
        Row r{};
        r.index = (int)i;
        VkPhysicalDeviceVulkan12Properties p12{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_PROPERTIES };
        VkPhysicalDeviceVulkan11Properties p11{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_1_PROPERTIES };
        VkPhysicalDeviceProperties2 p2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2 };
        p2.pNext = &p11;
        p11.pNext = &p12;
        vkGetPhysicalDeviceProperties2(pds[i], &p2);
        const auto& pr = p2.properties;
        r.name = pr.deviceName;
        r.vendorId = pr.vendorID;
        r.deviceId = pr.deviceID;
        switch (pr.vendorID)
        {
        case 0x10DE: r.vendor = "NVIDIA"; break;
        case 0x1002: r.vendor = "AMD"; break;
        case 0x8086: r.vendor = "Intel"; break;
        case 0x13B5: r.vendor = "ARM"; break;
        case 0x5143: r.vendor = "Qualcomm"; break;
        case 0x106B: r.vendor = "Apple"; break;
        case 0x10005: r.vendor = "Mesa"; break;
        default: r.vendor = fmt("0x%04X", pr.vendorID);
        }
        switch (pr.deviceType)
        {
        case VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU: r.type = "integrated"; break;
        case VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU: r.type = "discrete"; break;
        case VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU: r.type = "virtual"; break;
        case VK_PHYSICAL_DEVICE_TYPE_CPU: r.type = "cpu"; break;
        default: r.type = "other";
        }
        r.driverName = p12.driverName;
        r.driverId = (uint32_t)p12.driverID;
        std::memcpy(r.devUuid, p11.deviceUUID, 16);   // compared only, never printed
        std::memcpy(r.drvUuid, p11.driverUUID, 16);
        r.driverInfo = p12.driverInfo;
        uint32_t dv = pr.driverVersion;
        r.driverVersion = pr.vendorID == 0x10DE ? fmt("%u.%u.%u.%u", dv >> 22, (dv >> 14) & 0xFF, (dv >> 6) & 0xFF, dv & 0x3F) : ver(dv);
        r.api = ver(pr.apiVersion);
        r.conformance = fmt("%u.%u.%u.%u", p12.conformanceVersion.major, p12.conformanceVersion.minor, p12.conformanceVersion.subminor, p12.conformanceVersion.patch);
        r.denormIndep = (uint32_t)p12.denormBehaviorIndependence;
        r.dp = p12.shaderDenormPreserveFloat32;
        r.ftz = p12.shaderDenormFlushToZeroFloat32;
        r.rte = p12.shaderRoundingModeRTEFloat32;
        r.szinp = p12.shaderSignedZeroInfNanPreserveFloat32;
        uint32_t ne = 0;
        vkEnumerateDeviceExtensionProperties(pds[i], nullptr, &ne, nullptr);
        std::vector<VkExtensionProperties> ex(ne);
        vkEnumerateDeviceExtensionProperties(pds[i], nullptr, &ne, ex.data());
        bool hasFma = false, hasFc2 = false;
        for (auto& e : ex) hasFma |= !std::strcmp(e.extensionName, "VK_KHR_shader_fma");
        for (auto& e : ex) hasFc2 |= !std::strcmp(e.extensionName, VK_KHR_SHADER_FLOAT_CONTROLS_2_EXTENSION_NAME);
        VkPhysicalDeviceShaderFloatControls2FeaturesKHR ffc2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_FLOAT_CONTROLS_2_FEATURES_KHR };
        VkPhysicalDeviceShaderFmaFeaturesKHR ffma{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_SHADER_FMA_FEATURES_KHR };
        VkPhysicalDeviceVulkan12Features f12{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES };
        VkPhysicalDeviceFeatures2 f2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2 };
        f2.pNext = &f12;
        void** tail = &f12.pNext;
        if (hasFma) { *tail = &ffma; tail = &ffma.pNext; }
        if (hasFc2) *tail = &ffc2;
        vkGetPhysicalDeviceFeatures2(pds[i], &f2);
        r.fc2 = hasFc2 && ffc2.shaderFloatControls2;
        r.int64 = f2.features.shaderInt64;
        r.atom64 = f12.shaderBufferInt64Atomics;
        r.fma = hasFma && ffma.shaderFmaFloat32;

        Dev d;
        bool software = pr.deviceType == VK_PHYSICAL_DEVICE_TYPE_CPU;
        // The modules declare RoundingModeRTE 32 (RULES.md §2): a device without
        // it may not run them.
        if (!r.rte) r.verdict = "NO: shaderRoundingModeRTEFloat32 not supported";
        else if (!open(d, pds[i], r.int64 && r.atom64)) r.verdict = "NO: " + d.error;
        else
        {
            d.denormPreserve = r.dp;
            r.probe = runProbe(d, want);
            r.verdict = !cpuOk ? "NO: CPU reference broken"
                : !r.probe.passed ? "NO: " + r.probe.reason
                : software ? "PASS, software implementation: a third reference, not evidence for GPUs"
                : "YES: bit-identical to the CPU reference";
            if (cpuOk && r.probe.passed && !software) trusted++;
            if (doBench && r.probe.ran && d.qp)
            {
                r.ratios = { { "softDivFast / a÷b", "b_div_fast", "b_div_hw", 0 }, { "softDiv / a÷b", "b_div_soft", "b_div_hw", 0 },
                             { "detDiv / a÷b", "b_det_div", "b_div_hw", 0 }, { "softSqrtFast / sqrt", "b_sqrt_fast", "b_sqrt_hw", 0 },
                             { "softSin / sin", "b_sin_soft", "b_sin_hw", 0 }, { "softExp / exp", "b_exp_soft", "b_exp_hw", 0 },
                             { "softLog / log", "b_log_soft", "b_log_hw", 0 }, { "softPow / pow", "b_pow_soft", "b_pow_hw", 0 } };
                r.benched = bench(d, r.ratios, r.fbmUs);
                freeBufs(d);
                // Twice: the first run includes pipeline creation and clock ramp-up;
                // the second is the one timed. Both must match the CPU reference.
                if (r.int64 && r.atom64)
                {
                    DepResult a = depressions(d);
                    freeBufs(d);
                    r.dep = depressions(d);
                    if (r.dep.ran && !(a.ran && a.heights && a.filled && a.flatDist && a.receiver && a.area))
                    { r.dep.filled = false; r.dep.skipped = "first run differed"; }
                    freeBufs(d);
                }
                else r.dep.skipped = "needs shaderInt64 and shaderBufferInt64Atomics";
            }
        }
        close(d);
        std::printf("%-2d %-36s %-10s %-22s %-8s %-10s %s\n", r.index, trimTo(r.name, 36).c_str(), r.type.c_str(), trimTo(r.driverInfo, 22).c_str(),
                    r.api.c_str(), r.dp ? "can keep" : "may flush", r.verdict.c_str());
        if (doDiag)
        {
            // A separate device, so the verdict above comes from the same device setup as before.
            Dev dd;
            unsigned have = (r.dp ? N_DP : 0) | (r.ftz ? N_FTZ : 0) | (r.rte ? N_RTE : 0) | (r.szinp ? N_SZ : 0) | (r.fc2 ? N_FC2 : 0);
            if (!open(dd, pds[i], false, r.fc2)) r.diagSkipped = dd.error;
            else
            {
                std::deque<std::vector<uint32_t>> keep;
                for (const Variant& v : kVariants)
                {
                    r.variants.push_back(runVariant(dd, v, have, want, wantDetail, keep));
                    freeBufs(dd);
                    const VariantResult& vr = r.variants.back();
                    std::printf("     %-20s %s\n", v.name, !vr.ran ? ("not run: " + vr.reason).c_str()
                                : fmt("%s; parts differing %d", laneText(vr.lanes).c_str(), vr.detailParts).c_str());
                }
                r.diagRan = true;
            }
            close(dd);
        }
        rows.push_back(r);
    }
    vkDestroyInstance(inst, nullptr);
    for (size_t k = 0; k < rows.size(); k++)
        for (size_t j = 0; j < k; j++)
            if (!std::memcmp(rows[k].devUuid, rows[j].devUuid, 16))
            {
                if (!std::memcmp(rows[k].drvUuid, rows[j].drvUuid, 16)) { if (rows[k].duplicateOf < 0) rows[k].duplicateOf = (int)j; }
                else if (rows[k].sameGpuAs < 0) rows[k].sameGpuAs = (int)j;
            }
    for (auto& r : rows)
        if (r.duplicateOf >= 0 || r.sameGpuAs >= 0)
            std::printf("note: device %d %s\n", r.index, r.duplicateOf >= 0 ? fmt("is listed again: same device and driver UUID as device %d (the driver is registered twice)", r.duplicateOf).c_str()
                                                                         : fmt("is the same GPU as device %d with another driver", r.sameGpuAs).c_str());
    std::printf("\n%s\n", trusted > 0 ? fmt("%d device(s) can be used for bit-exact results; use the CPU path elsewhere.", trusted).c_str()
                                     : "No device passed: use the CPU path.");

    char date[32];
    std::time_t now = std::time(nullptr);
    std::strftime(date, sizeof date, "%Y-%m-%d %H:%M", std::localtime(&now));
#ifdef __clang__
    std::string runtime = fmt("C++ (clang %d.%d.%d), static executable", __clang_major__, __clang_minor__, __clang_patchlevel__);
#else
    std::string runtime = fmt("C++ (gcc %d.%d.%d), static executable", __GNUC__, __GNUC_MINOR__, __GNUC_PATCHLEVEL__);
#endif
    std::string cpuRef = cpuOk ? "ok" : fmt("broken, digest 0x%016llX", (unsigned long long)digest);
    std::string audit = "not run in the C++ build (the embedded selftest.precise.spv is the module the C# self-test audits)";
    std::string scope = "Vulkan SPIR-V compiled with NoContraction (slangc -fp-mode precise), RoundingModeRTE 32, and DenormPreserve 32 where the device reports it; not WebGPU/WGSL";

    // Benchmarks: bench text shared by both outputs.
    for (auto& r : rows)
        if (r.benched)
            std::printf("%s: fBm %.1f us; depressions 1024^2 %s\n", r.name.c_str(), r.fbmUs,
                        r.dep.ran ? fmt("%.1f ms GPU, outputs %s", r.dep.gpuMs, r.dep.heights && r.dep.filled && r.dep.flatDist && r.dep.receiver && r.dep.area ? "identical to the CPU reference" : "DIFFERENT").c_str()
                                  : ("not run: " + r.dep.skipped).c_str());

    if (jsonPath)
    {
        std::string j = "{\n";
        j += "  \"tool\": \"bitexact-selftest-cpp\",\n";
        j += "  \"version\": 4,\n";
        j += "  \"date\": " + jsonStr(date) + ",\n";
        j += "  \"os\": " + jsonStr(osName()) + ",\n";
        j += "  \"runtime\": " + jsonStr(runtime) + ",\n";
        j += "  \"scope\": " + jsonStr(scope) + ",\n";
        j += "  \"cpuReference\": " + jsonStr(cpuRef) + ",\n";
        j += "  \"spirv\": \"selftest.precise.spv\",\n";
        j += "  \"spirvAudit\": " + jsonStr(audit) + ",\n";
        j += fmt("  \"trustedDevices\": %d,\n", trusted);
        j += "  \"devices\": [";
        for (size_t k = 0; k < rows.size(); k++)
        {
            const Row& r = rows[k];
            j += k ? ",\n    {\n" : "\n    {\n";
            j += fmt("      \"index\": %d,\n", r.index);
            j += "      \"name\": " + jsonStr(r.name) + ",\n";
            j += "      \"vendor\": " + jsonStr(r.vendor) + ",\n";
            j += fmt("      \"vendorId\": \"0x%04X\",\n      \"deviceId\": \"0x%04X\",\n", r.vendorId, r.deviceId);
            j += "      \"type\": " + jsonStr(r.type) + ",\n";
            j += "      \"driverName\": " + jsonStr(r.driverName) + ",\n";
            j += "      \"driverInfo\": " + jsonStr(r.driverInfo) + ",\n";
            j += "      \"driverVersion\": " + jsonStr(r.driverVersion) + ",\n";
            j += "      \"apiVersion\": " + jsonStr(r.api) + ",\n";
            j += "      \"conformance\": " + jsonStr(r.conformance) + ",\n";
            j += fmt("      \"floatControls\": {\n        \"shaderDenormPreserveFloat32\": %s,\n        \"shaderDenormFlushToZeroFloat32\": %s,\n"
                     "        \"shaderRoundingModeRTEFloat32\": %s,\n        \"shaderSignedZeroInfNanPreserveFloat32\": %s,\n        \"denormBehaviorIndependence\": %u\n      },\n",
                     jb(r.dp), jb(r.ftz), jb(r.rte), jb(r.szinp), r.denormIndep);
            j += fmt("      \"features\": {\n        \"VK_KHR_shader_fma.shaderFmaFloat32\": %s,\n        \"shaderFloatControls2\": %s,\n        \"shaderInt64\": %s,\n        \"shaderBufferInt64Atomics\": %s\n      },\n",
                     jb(r.fma), jb(r.fc2), jb(r.int64), jb(r.atom64));
            j += fmt("      \"driverId\": %u,\n", r.driverId);
            j += r.duplicateOf >= 0 ? fmt("      \"duplicateOf\": %d,\n", r.duplicateOf) : std::string("      \"duplicateOf\": null,\n");
            j += r.sameGpuAs >= 0 ? fmt("      \"sameGpuOtherDriverAs\": %d,\n", r.sameGpuAs) : std::string("      \"sameGpuOtherDriverAs\": null,\n");
            if (!r.probe.ran) j += "      \"probe\": null,\n";
            else
            {
                j += fmt("      \"probe\": {\n        \"passed\": %s,\n        \"reason\": %s,\n        \"laneMismatches\": {\n          \"contraction\": %d,\n          \"fbm\": %d,\n          \"softmath\": %d,\n          \"integer\": %d\n        },\n        \"ms\": %.2f,\n        \"mismatches\": [",
                         jb(r.probe.passed), jsonStr(r.probe.reason).c_str(), r.probe.lanes[0], r.probe.lanes[1], r.probe.lanes[2], r.probe.lanes[3], r.probe.ms);
                bool first = true;
                for (int i = 0; i < 256 && (int)r.probe.got.size() == 256; i++)
                    if (r.probe.got[i] != want[i])
                    {
                        j += fmt("%s\n          { \"entry\": %d, \"lane\": \"%s\", \"input\": %s, \"gpu\": %s, \"cpu\": %s }", first ? "" : ",", i / 4, kLaneNames[i % 4],
                                 inputBits(i / 4).c_str(), hex8(r.probe.got[i]).c_str(), hex8(want[i]).c_str());
                        first = false;
                    }
                j += first ? "]\n      },\n" : "\n        ]\n      },\n";
            }
            j += "      \"declaredFloatControls\": " + jsonStr(r.dp ? "RoundingModeRTE 32, DenormPreserve 32" : "RoundingModeRTE 32") + ",\n";
            j += "      \"verdict\": " + jsonStr(r.verdict) + ",\n";
            if (!r.diagRan) j += "      \"diagnostics\": " + (doDiag ? "{ \"ran\": false, \"reason\": " + jsonStr(r.diagSkipped) + " }" : std::string("null")) + ",\n";
            else
            {
                j += "      \"diagnostics\": [";
                for (size_t q = 0; q < r.variants.size(); q++)
                {
                    const VariantResult& vr = r.variants[q];
                    j += (q ? ",\n" : "\n") + std::string("        {\n          \"variant\": ") + jsonStr(vr.v->name) + ",\n          \"what\": " + jsonStr(vr.v->what) + ",\n";
                    j += fmt("          \"control\": %s,\n          \"ran\": %s,\n", jb(vr.v->control), jb(vr.ran));
                    if (!vr.ran) { j += "          \"reason\": " + jsonStr(vr.reason) + "\n        }"; continue; }
                    j += fmt("          \"probeLaneMismatches\": { \"contraction\": %d, \"fbm\": %d, \"softmath\": %d, \"integer\": %d },\n",
                             vr.lanes[0], vr.lanes[1], vr.lanes[2], vr.lanes[3]);
                    j += fmt("          \"partsDiffering\": %d,\n          \"fixCandidatesDiffering\": {", vr.detailParts);
                    for (int f = 0; f < 8; f++) j += fmt("%s \"%s\": %d", f ? "," : "", detailName(kFixFirst + f).c_str(), vr.fixDiffs[f]);
                    j += fmt(" },\n          \"info\": { \"fastPathChoicesDiffering\": %d, \"estimatesDiffering\": %d, \"divEstimateMaxUlp\": %u, \"sqrtEstimateMaxUlp\": %u, \"sqrtMaxUlp\": %u },\n",
                             vr.infoPathDiffs, vr.infoEstimateDiffs, vr.estMaxUlp[0], vr.estMaxUlp[1], vr.estMaxUlp[2]);
                    j += "          \"mismatches\": [";
                    for (size_t m = 0; m < vr.mis.size(); m++)
                    {
                        const Mismatch& x = vr.mis[m];
                        j += fmt("%s\n            { \"entry\": %d, \"part\": %s, \"input\": %s, \"gpu\": %s, \"cpu\": %s }", m ? "," : "", x.entry,
                                 jsonStr(detailName(x.part)).c_str(), inputBits(x.entry).c_str(), hex8(x.gpu).c_str(), hex8(x.cpu).c_str());
                    }
                    j += vr.mis.empty() ? "]" : "\n          ]";
                    int total = vr.detailParts;
                    for (int f = 0; f < 8; f++) total += vr.fixDiffs[f];
                    j += fmt(",\n          \"listed\": %d,\n          \"total\": %d\n        }", (int)vr.mis.size(), total);
                }
                j += "\n      ],\n";
            }
            if (!r.benched) j += "      \"softwareOverHardware\": null,\n      \"fbmUs\": null,\n      \"depressions1024\": null\n    }";
            else
            {
                j += "      \"softwareOverHardware\": {";
                for (size_t q = 0; q < r.ratios.size(); q++)
                    j += fmt("%s\n        %s: %.2f", q ? "," : "", jsonStr(r.ratios[q].name).c_str(), r.ratios[q].value);
                j += "\n      },\n";
                j += fmt("      \"fbmUs\": %.1f,\n", r.fbmUs);
                if (!r.dep.ran) j += "      \"depressions1024\": { \"ran\": false, \"reason\": " + jsonStr(r.dep.skipped) + " }\n    }";
                else
                    j += fmt("      \"depressions1024\": {\n        \"ran\": true,\n        \"identicalToCpu\": { \"heights\": %s, \"filled\": %s, \"flatDistance\": %s, \"receiver\": %s, \"area\": %s },\n"
                             "        \"gpuMs\": %.1f,\n        \"wallMs\": %.1f,\n        \"boruvkaRounds\": %d,\n        \"submissions\": %d\n      }\n    }",
                             jb(r.dep.heights), jb(r.dep.filled), jb(r.dep.flatDist), jb(r.dep.receiver), jb(r.dep.area), r.dep.gpuMs, r.dep.wallMs, r.dep.boruvkaRounds, r.dep.submissions);
            }
        }
        j += "\n  ]\n}\n";
        if (FILE* f = std::fopen(jsonPath, "wb")) { std::fwrite(j.data(), 1, j.size(), f); std::fclose(f); }
        else std::printf("cannot write %s\n", jsonPath);
    }
    if (mdPath)
    {
        std::string m = "# bitexact-selftest summary\n\n";
        m += "- tool: bitexact-selftest-cpp\n";
        m += std::string("- date: ") + date + "\n- os: " + osName() + "\n- runtime: " + runtime + "\n- scope: " + scope + "\n";
        m += "- cpuReference: " + cpuRef + "\n- spirv: selftest.precise.spv\n- spirvAudit: " + audit + "\n" + fmt("- trustedDevices: %d\n\n", trusted);
        m += "| # | device | type | driver | API | denorm preserve / flush | RTE | SZInfNan | FMA ext | int64 atomics | probe | verdict |\n";
        m += "|---|---|---|---|---|---|---|---|---|---|---|---|\n";
        auto B = [](bool b) { return b ? "True" : "False"; };
        for (auto& r : rows)
        {
            std::string probe = !r.probe.ran ? "not run" : r.probe.passed ? fmt("pass (%.2f ms)", r.probe.ms) : "fail: " + r.probe.reason;
            m += fmt("| %d | %s | %s | %s | %s | %s / %s | %s | %s | %s | %s | %s | %s |\n", r.index, r.name.c_str(), r.type.c_str(), r.driverInfo.c_str(), r.api.c_str(),
                     B(r.dp), B(r.ftz), B(r.rte), B(r.szinp), B(r.fma), B(r.atom64), probe.c_str(), r.verdict.c_str());
        }
        for (auto& r : rows)
        {
            if (r.duplicateOf >= 0) m += fmt("\nDevice %d has the same device and driver UUID as device %d: the driver is registered twice.\n", r.index, r.duplicateOf);
            else if (r.sameGpuAs >= 0) m += fmt("\nDevice %d is the same GPU as device %d, with another driver.\n", r.index, r.sameGpuAs);
        }
        for (auto& r : rows)
        {
            if (!r.diagRan) continue;
            m += "\nDiagnostics, " + r.name + fmt(" (device %d): the probe and its parts in other compilations\n\n", r.index);
            m += "| variant | probe | parts differing | fix candidates differing (sin1 exp1 sin2 exp2 sin3 exp3 lane1 lane3) | first differences |\n|---|---|---|---|---|\n";
            for (auto& vr : r.variants)
            {
                if (!vr.ran) { m += std::string("| ") + vr.v->name + " | not run: " + vr.reason + " | | | |\n"; continue; }
                std::string fx, first;
                for (int f = 0; f < 8; f++) fx += fmt("%s%d", f ? " " : "", vr.fixDiffs[f]);
                for (size_t q = 0; q < vr.mis.size() && q < 4; q++)
                    first += fmt("%s#%d %s: %08X, CPU %08X", q ? "; " : "", vr.mis[q].entry, detailName(vr.mis[q].part).c_str(), vr.mis[q].gpu, vr.mis[q].cpu);
                m += fmt("| %s%s | %s | %d | %s | %s |\n", vr.v->name, vr.v->control ? " (control)" : "", laneText(vr.lanes).c_str(), vr.detailParts, fx.c_str(), first.c_str());
            }
        }
        bool any = false;
        for (auto& r : rows) any |= r.benched;
        if (any)
        {
            m += "\nSoftware function time / hardware instruction time (median, 2^20 threads × 64 calls):\n\n| device |";
            const Row* first = nullptr;
            for (auto& r : rows) if (r.benched) { first = &r; break; }
            for (auto& q : first->ratios) m += std::string(" ") + q.name + " |";
            m += "\n|---|";
            for (size_t q = 0; q < first->ratios.size(); q++) m += "---|";
            m += "\n";
            for (auto& r : rows)
                if (r.benched)
                {
                    m += "| " + r.name + " |";
                    for (auto& q : r.ratios) m += fmt(" ×%.2f |", q.value);
                    m += "\n";
                }
            m += "\nfBm (8 octaves, 2^20 threads) and the depression pipeline on the 1024² map (basin-merging fill, breadth-first flat distances, receivers, drainage area) against the CPU reference:\n\n";
            m += "| device | fBm µs | depressions GPU ms | wall ms | submissions | heights / filled / flat distance / receiver / area |\n|---|---|---|---|---|---|\n";
            auto E = [](bool b) { return b ? "=" : "DIFFERENT"; };
            for (auto& r : rows)
                if (r.benched)
                {
                    if (r.dep.ran)
                        m += fmt("| %s | %.1f | %.1f | %.1f | %d | %s / %s / %s / %s / %s |\n", r.name.c_str(), r.fbmUs, r.dep.gpuMs, r.dep.wallMs, r.dep.submissions,
                                 E(r.dep.heights), E(r.dep.filled), E(r.dep.flatDist), E(r.dep.receiver), E(r.dep.area));
                    else m += fmt("| %s | %.1f | not run: %s | | | |\n", r.name.c_str(), r.fbmUs, r.dep.skipped.c_str());
                }
        }
        if (FILE* f = std::fopen(mdPath, "wb")) { std::fwrite(m.data(), 1, m.size(), f); std::fclose(f); }
        else std::printf("cannot write %s\n", mdPath);
    }
    bool depOk = true;
    for (auto& r : rows) if (r.dep.ran) depOk &= r.dep.heights && r.dep.filled && r.dep.flatDist && r.dep.receiver && r.dep.area;
    return cpuOk && trusted > 0 && depOk ? 0 : 1;
}
