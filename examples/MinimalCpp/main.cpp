// Minimal C++ use of the library: for every Vulkan device, run the self-test
// kernel and a 256 x 256 height map on the GPU and compare both bit for bit
// with the CPU reference that slangc generated from the same Slang code
// (reference.slang -> reference.cpp). Build and run: build.ps1.
//
// Vulkan is loaded at run time (vulkan-1.dll / libvulkan.so.1), so only the
// Vulkan headers are needed to compile.
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>

#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <vector>

#ifdef _WIN32
#include <windows.h>
static void* openVulkan() { return (void*)LoadLibraryA("vulkan-1.dll"); }
static void* symbol(void* lib, const char* name) { return (void*)GetProcAddress((HMODULE)lib, name); }
#else
#include <dlfcn.h>
static void* openVulkan() { return dlopen("libvulkan.so.1", RTLD_NOW); }
static void* symbol(void* lib, const char* name) { return dlsym(lib, name); }
#endif

// The CPU reference (reference.slang, compiled by slangc to C++; exported with C linkage).
extern "C" void bx_ref_probe(uint32_t* inp, uint32_t* outp, int32_t n);
extern "C" void bx_ref_heights(uint32_t* outp, int32_t n, uint32_t octaves, uint32_t seed, uint32_t originX);

static PFN_vkGetInstanceProcAddr gipa;
#define VKF(name) static PFN_##name name;
#define VK_FUNCS(X) X(vkCreateInstance) X(vkDestroyInstance) X(vkEnumeratePhysicalDevices) \
    X(vkGetPhysicalDeviceProperties) X(vkGetPhysicalDeviceProperties2) X(vkGetPhysicalDeviceQueueFamilyProperties) X(vkGetPhysicalDeviceMemoryProperties) \
    X(vkCreateDevice) X(vkDestroyDevice) X(vkGetDeviceQueue) X(vkCreateBuffer) X(vkDestroyBuffer) \
    X(vkGetBufferMemoryRequirements) X(vkAllocateMemory) X(vkFreeMemory) X(vkBindBufferMemory) X(vkMapMemory) \
    X(vkCreateShaderModule) X(vkDestroyShaderModule) X(vkCreateDescriptorSetLayout) X(vkDestroyDescriptorSetLayout) \
    X(vkCreatePipelineLayout) X(vkDestroyPipelineLayout) X(vkCreateComputePipelines) X(vkDestroyPipeline) \
    X(vkCreateDescriptorPool) X(vkDestroyDescriptorPool) X(vkAllocateDescriptorSets) X(vkUpdateDescriptorSets) \
    X(vkCreateCommandPool) X(vkDestroyCommandPool) X(vkAllocateCommandBuffers) X(vkBeginCommandBuffer) \
    X(vkEndCommandBuffer) X(vkCmdBindPipeline) X(vkCmdBindDescriptorSets) X(vkCmdPushConstants) X(vkCmdDispatch) \
    X(vkQueueSubmit) X(vkQueueWaitIdle) X(vkResetCommandBuffer)
VK_FUNCS(VKF)

#define CHECK(x) do { VkResult r_ = (x); if (r_ != VK_SUCCESS) { std::printf("%s failed: %d\n", #x, (int)r_); return false; } } while (0)

struct Params { uint32_t count, octaves, seed, originX; };

// Probe inputs: four rows where a fused multiply-add gives a different answer
// than a separate multiply and add, then far-away coordinates and random
// normal floats. Any fixed table works: GPU and CPU see the same one.
static std::vector<uint32_t> probeInputs()
{
    std::vector<uint32_t> t(64 * 4);
    const uint32_t fixed[16] = { 0x3F800800u, 0x3F800800u, 0xBF801000u, 1u, 0xBF800800u, 0x3F800800u, 0x3F801000u, 2u,
                                 0x3F800800u, 0x40000800u, 0xC0001000u, 3u, 0x3FFFFFFFu, 0x3FFFFFFFu, 0xC0800000u, 4u };
    std::memcpy(t.data(), fixed, sizeof fixed);
    uint32_t state = 0xB17E8AC7u;
    auto next = [&]() { state = state * 747796405u + 2891336453u; uint32_t w = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u; return (w >> 22u) ^ w; };
    auto bits = [](float f) { uint32_t b; std::memcpy(&b, &f, 4); return b; };
    for (int i = 4; i < 64; i++)
    {
        uint32_t* r = &t[i * 4];
        if (i < 32)
        {
            for (int k = 0; k < 3; k++)
            {
                float m = 1e5f + float(next() >> 8) * (3.9e6f / 16777216.0f);
                r[k] = bits((next() & 1u) ? -m : m);
            }
            r[3] = next();
        }
        else
        {
            for (int k = 0; k < 3; k++)      // sign, exponent in [-8, 8), random significand
                r[k] = (next() & 0x80000000u) | ((119u + next() % 16u) << 23) | (next() & 0x7FFFFFu);
            r[3] = next();
        }
    }
    return t;
}

struct Gpu
{
    VkDevice dev = VK_NULL_HANDLE;
    VkQueue queue = VK_NULL_HANDLE;
    VkPhysicalDeviceMemoryProperties mem{};
    VkBuffer buf[2]{};
    VkDeviceMemory bufMem[2]{};
    void* map[2]{};
    VkDescriptorSetLayout dsl{};
    VkPipelineLayout layout{};
    VkPipeline probe{}, heights{};
    VkDescriptorPool pool{};
    VkDescriptorSet set{};
    VkCommandPool cmdPool{};
    VkCommandBuffer cmd{};
    VkShaderModule module{};
};

static bool makeBuffer(Gpu& g, int k, VkDeviceSize size)
{
    VkBufferCreateInfo bci{ VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO };
    bci.size = size;
    bci.usage = VK_BUFFER_USAGE_STORAGE_BUFFER_BIT;
    CHECK(vkCreateBuffer(g.dev, &bci, nullptr, &g.buf[k]));
    VkMemoryRequirements req;
    vkGetBufferMemoryRequirements(g.dev, g.buf[k], &req);
    const VkMemoryPropertyFlags want = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
    uint32_t type = UINT32_MAX;
    for (uint32_t i = 0; i < g.mem.memoryTypeCount; i++)
        if ((req.memoryTypeBits & (1u << i)) && (g.mem.memoryTypes[i].propertyFlags & want) == want) { type = i; break; }
    if (type == UINT32_MAX) { std::printf("no host-visible memory\n"); return false; }
    VkMemoryAllocateInfo mai{ VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO };
    mai.allocationSize = req.size;
    mai.memoryTypeIndex = type;
    CHECK(vkAllocateMemory(g.dev, &mai, nullptr, &g.bufMem[k]));
    CHECK(vkBindBufferMemory(g.dev, g.buf[k], g.bufMem[k], 0));
    CHECK(vkMapMemory(g.dev, g.bufMem[k], 0, VK_WHOLE_SIZE, 0, &g.map[k]));
    return true;
}

// RULES.md §2: on a device that reports shaderDenormPreserveFloat32, also
// declare DenormPreserve 32 (capability 4464, execution mode 4459) on every
// entry point. The module already declares RoundingModeRTE, so it has the
// float-controls extension or is SPIR-V 1.4+.
static std::vector<uint32_t> addDenormPreserve(const std::vector<uint32_t>& w)
{
    size_t lastCap = 0, lastMode = 0;
    std::vector<uint32_t> entries;
    for (size_t i = 5; i < w.size();)
    {
        uint32_t op = w[i] & 0xFFFFu, len = w[i] >> 16;
        if (len == 0 || i + len > w.size()) return w;
        if (op == 17) lastCap = i + len;
        if (op == 15) { entries.push_back(w[i + 2]); lastMode = i + len; }
        if (op == 16 || op == 331) lastMode = i + len;
        i += len;
    }
    std::vector<uint32_t> out;
    for (size_t i = 0; i <= w.size(); i++)
    {
        if (i == lastCap) out.insert(out.end(), { (2u << 16) | 17u, 4464u });
        if (i == lastMode)
            for (uint32_t e : entries) out.insert(out.end(), { (4u << 16) | 16u, e, 4459u, 32u });
        if (i < w.size()) out.push_back(w[i]);
    }
    return out;
}

static bool setup(Gpu& g, VkPhysicalDevice pd, const std::vector<uint32_t>& spirv)
{
    uint32_t nq = 0;
    vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, nullptr);
    std::vector<VkQueueFamilyProperties> qf(nq);
    vkGetPhysicalDeviceQueueFamilyProperties(pd, &nq, qf.data());
    uint32_t family = UINT32_MAX;
    for (uint32_t i = 0; i < nq; i++)
        if (qf[i].queueFlags & VK_QUEUE_COMPUTE_BIT) { family = i; break; }
    if (family == UINT32_MAX) return false;
    float prio = 1.0f;
    VkDeviceQueueCreateInfo qci{ VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO };
    qci.queueFamilyIndex = family;
    qci.queueCount = 1;
    qci.pQueuePriorities = &prio;
    VkDeviceCreateInfo dci{ VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO };
    dci.queueCreateInfoCount = 1;
    dci.pQueueCreateInfos = &qci;
    CHECK(vkCreateDevice(pd, &dci, nullptr, &g.dev));
    vkGetDeviceQueue(g.dev, family, 0, &g.queue);
    vkGetPhysicalDeviceMemoryProperties(pd, &g.mem);
    if (!makeBuffer(g, 0, 64 * 16) || !makeBuffer(g, 1, 65536 * 4)) return false;

    VkShaderModuleCreateInfo smci{ VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO };
    smci.codeSize = spirv.size() * 4;
    smci.pCode = spirv.data();
    CHECK(vkCreateShaderModule(g.dev, &smci, nullptr, &g.module));
    VkDescriptorSetLayoutBinding b[2]{};
    for (uint32_t i = 0; i < 2; i++)
        b[i] = { i, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1, VK_SHADER_STAGE_COMPUTE_BIT, nullptr };
    VkDescriptorSetLayoutCreateInfo dslci{ VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO };
    dslci.bindingCount = 2;
    dslci.pBindings = b;
    CHECK(vkCreateDescriptorSetLayout(g.dev, &dslci, nullptr, &g.dsl));
    VkPushConstantRange pcr{ VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof(Params) };
    VkPipelineLayoutCreateInfo plci{ VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO };
    plci.setLayoutCount = 1;
    plci.pSetLayouts = &g.dsl;
    plci.pushConstantRangeCount = 1;
    plci.pPushConstantRanges = &pcr;
    CHECK(vkCreatePipelineLayout(g.dev, &plci, nullptr, &g.layout));
    for (int k = 0; k < 2; k++)
    {
        VkComputePipelineCreateInfo cpci{ VK_STRUCTURE_TYPE_COMPUTE_PIPELINE_CREATE_INFO };
        cpci.stage = { VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO, nullptr, 0, VK_SHADER_STAGE_COMPUTE_BIT,
                       g.module, k == 0 ? "probe" : "heights", nullptr };
        cpci.layout = g.layout;
        CHECK(vkCreateComputePipelines(g.dev, VK_NULL_HANDLE, 1, &cpci, nullptr, k == 0 ? &g.probe : &g.heights));
    }
    VkDescriptorPoolSize ps{ VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 2 };
    VkDescriptorPoolCreateInfo dpci{ VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO };
    dpci.maxSets = 1;
    dpci.poolSizeCount = 1;
    dpci.pPoolSizes = &ps;
    CHECK(vkCreateDescriptorPool(g.dev, &dpci, nullptr, &g.pool));
    VkDescriptorSetAllocateInfo dsai{ VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO };
    dsai.descriptorPool = g.pool;
    dsai.descriptorSetCount = 1;
    dsai.pSetLayouts = &g.dsl;
    CHECK(vkAllocateDescriptorSets(g.dev, &dsai, &g.set));
    VkDescriptorBufferInfo bi[2] = { { g.buf[0], 0, VK_WHOLE_SIZE }, { g.buf[1], 0, VK_WHOLE_SIZE } };
    VkWriteDescriptorSet wr[2]{};
    for (int i = 0; i < 2; i++)
    {
        wr[i].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
        wr[i].dstSet = g.set;
        wr[i].dstBinding = (uint32_t)i;
        wr[i].descriptorCount = 1;
        wr[i].descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
        wr[i].pBufferInfo = &bi[i];
    }
    vkUpdateDescriptorSets(g.dev, 2, wr, 0, nullptr);
    VkCommandPoolCreateInfo cpci{ VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO };
    cpci.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
    cpci.queueFamilyIndex = family;
    CHECK(vkCreateCommandPool(g.dev, &cpci, nullptr, &g.cmdPool));
    VkCommandBufferAllocateInfo cbai{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO };
    cbai.commandPool = g.cmdPool;
    cbai.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
    cbai.commandBufferCount = 1;
    CHECK(vkAllocateCommandBuffers(g.dev, &cbai, &g.cmd));
    return true;
}

static bool run(Gpu& g, VkPipeline pipe, Params pc, uint32_t groups)
{
    CHECK(vkResetCommandBuffer(g.cmd, 0));
    VkCommandBufferBeginInfo bi{ VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
    CHECK(vkBeginCommandBuffer(g.cmd, &bi));
    vkCmdBindPipeline(g.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, pipe);
    vkCmdBindDescriptorSets(g.cmd, VK_PIPELINE_BIND_POINT_COMPUTE, g.layout, 0, 1, &g.set, 0, nullptr);
    vkCmdPushConstants(g.cmd, g.layout, VK_SHADER_STAGE_COMPUTE_BIT, 0, sizeof pc, &pc);
    vkCmdDispatch(g.cmd, groups, 1, 1);
    CHECK(vkEndCommandBuffer(g.cmd));
    VkSubmitInfo si{ VK_STRUCTURE_TYPE_SUBMIT_INFO };
    si.commandBufferCount = 1;
    si.pCommandBuffers = &g.cmd;
    CHECK(vkQueueSubmit(g.queue, 1, &si, VK_NULL_HANDLE));
    CHECK(vkQueueWaitIdle(g.queue));   // host-coherent memory: results visible after the wait
    return true;
}

static void destroy(Gpu& g)
{
    if (!g.dev) return;
    vkDestroyCommandPool(g.dev, g.cmdPool, nullptr);
    vkDestroyDescriptorPool(g.dev, g.pool, nullptr);
    vkDestroyPipeline(g.dev, g.probe, nullptr);
    vkDestroyPipeline(g.dev, g.heights, nullptr);
    vkDestroyPipelineLayout(g.dev, g.layout, nullptr);
    vkDestroyDescriptorSetLayout(g.dev, g.dsl, nullptr);
    vkDestroyShaderModule(g.dev, g.module, nullptr);
    for (int k = 0; k < 2; k++) { vkDestroyBuffer(g.dev, g.buf[k], nullptr); vkFreeMemory(g.dev, g.bufMem[k], nullptr); }
    vkDestroyDevice(g.dev, nullptr);
}

int main(int argc, char** argv)
{
    const char* spvPath = argc > 1 ? argv[1] : "shaders.spv";
    std::ifstream f(spvPath, std::ios::binary | std::ios::ate);
    if (!f) { std::printf("cannot open %s (run build.ps1)\n", spvPath); return 2; }
    std::vector<uint32_t> spirv((size_t)f.tellg() / 4);
    f.seekg(0);
    f.read((char*)spirv.data(), (std::streamsize)spirv.size() * 4);

    void* lib = openVulkan();
    if (!lib) { std::printf("no Vulkan loader\n"); return 2; }
    gipa = (PFN_vkGetInstanceProcAddr)symbol(lib, "vkGetInstanceProcAddr");
    vkCreateInstance = (PFN_vkCreateInstance)gipa(nullptr, "vkCreateInstance");
    VkApplicationInfo app{ VK_STRUCTURE_TYPE_APPLICATION_INFO };
    app.pApplicationName = "gpu-bitexact MinimalCpp";
    app.apiVersion = VK_API_VERSION_1_3;
    VkInstanceCreateInfo ici{ VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO };
    ici.pApplicationInfo = &app;
    VkInstance inst;
    if (vkCreateInstance(&ici, nullptr, &inst) != VK_SUCCESS) { std::printf("vkCreateInstance failed\n"); return 2; }
#define VKL(name) name = (PFN_##name)gipa(inst, #name);
    VK_FUNCS(VKL)

    // CPU reference, once.
    auto in = probeInputs();
    std::vector<uint32_t> probeRef(64 * 4), heightRef(65536);
    bx_ref_probe(in.data(), probeRef.data(), 64);
    const Params hp{ 65536, 8, 42, 1000000 };
    bx_ref_heights(heightRef.data(), 65536, hp.octaves, hp.seed, hp.originX);

    uint32_t n = 0;
    vkEnumeratePhysicalDevices(inst, &n, nullptr);
    std::vector<VkPhysicalDevice> pds(n);
    vkEnumeratePhysicalDevices(inst, &n, pds.data());
    int trusted = 0;
    for (uint32_t d = 0; d < n; d++)
    {
        VkPhysicalDeviceProperties props;
        vkGetPhysicalDeviceProperties(pds[d], &props);
        // The module declares RoundingModeRTE (RULES.md §2): the device must support it.
        VkPhysicalDeviceVulkan12Properties p12{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_PROPERTIES };
        VkPhysicalDeviceProperties2 p2{ VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2, &p12 };
        vkGetPhysicalDeviceProperties2(pds[d], &p2);
        if (!p12.shaderRoundingModeRTEFloat32) { std::printf("%s: no shaderRoundingModeRTEFloat32 -> do not use for shared results\n", props.deviceName); continue; }
        Gpu g;
        if (!setup(g, pds[d], p12.shaderDenormPreserveFloat32 ? addDenormPreserve(spirv) : spirv)) { std::printf("%s: setup failed\n", props.deviceName); destroy(g); continue; }
        // 1. Self-test: the probe table, compared with the CPU word for word.
        std::memcpy(g.map[0], in.data(), in.size() * 4);
        run(g, g.probe, Params{ 64, 0, 0, 0 }, 1);
        int probeSame = 0;
        for (int i = 0; i < 64 * 4; i++) probeSame += ((uint32_t*)g.map[1])[i] == probeRef[i];
        // 2. Height map, 4 cells per thread.
        run(g, g.heights, hp, 65536 / 4 / 64);
        int same = 0;
        for (int i = 0; i < 65536; i++) same += ((uint32_t*)g.map[1])[i] == heightRef[i];
        bool ok = probeSame == 256 && same == 65536;
        trusted += ok && props.deviceType != VK_PHYSICAL_DEVICE_TYPE_CPU;
        std::printf("%s: self-test %d/256 words identical, heights %d/65536 identical -> %s\n", props.deviceName,
                    probeSame, same, ok ? "bit-exact" : "do not use for shared results");
        destroy(g);
    }
    vkDestroyInstance(inst, nullptr);
    return trusted > 0 ? 0 : 1;
}
