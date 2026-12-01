// Control for the poison check: the same shape as bad_uninit, every element
// written before it is read. Must pass.
[[vk::binding(0, 0)]] RWStructuredBuffer<uint> gOut;

[shader("compute")][numthreads(1, 1, 1)]
void main()
{
    uint v[4];
    for (uint k = 0u; k < 4u; k++) v[k] = k;
    v[gOut[0] & 1u] = 7u;
    gOut[1] = v[(gOut[0] & 1u) + 2u];
}
