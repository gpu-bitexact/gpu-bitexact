// Inside the subset when compiled with -fp-mode precise; without it the audit must reject it (control).
struct Params { uint count; uint iters; uint seed; uint base; };
[[vk::push_constant]] ConstantBuffer<Params> pc;
[[vk::binding(0, 0)]] StructuredBuffer<uint4> gIn;
[[vk::binding(1, 0)]] RWStructuredBuffer<uint4> gOut;

[shader("compute")][numthreads(64, 1, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    float x = asfloat(gIn[id.x].x), y = asfloat(gIn[id.x].y);
    gOut[id.x] = uint4(asuint(x * y + 1.0f), 0u, 0u, 0u);
}
