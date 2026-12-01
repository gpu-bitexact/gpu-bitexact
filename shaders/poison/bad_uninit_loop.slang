// Deliberately takes a loop count from a local that was never written:
// the poison check must report it, and the loop watchdog must stop the loop.
[[vk::binding(0, 0)]] RWStructuredBuffer<uint> gOut;

[shader("compute")][numthreads(1, 1, 1)]
void main()
{
    uint n[2];
    n[gOut[0] & 1u] = 3u;      // writes n[0] or n[1]
    uint count = 0u;
    for (uint i = 0u; i < n[(gOut[0] & 1u) ^ 1u]; i++)   // reads the other one
        count += 1u;
    gOut[1] = count;
}
