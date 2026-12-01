// Deliberately reads an element of a local array that was never written:
// the poison check (bitexact-check poison-fixtures) must report it.
[[vk::binding(0, 0)]] RWStructuredBuffer<uint> gOut;

[shader("compute")][numthreads(1, 1, 1)]
void main()
{
    uint v[4];
    v[gOut[0] & 1u] = 7u;      // writes v[0] or v[1]
    gOut[1] = v[(gOut[0] & 1u) + 2u];   // reads v[2] or v[3]
}
