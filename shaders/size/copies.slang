// Fixture for tools/BitExactCheck `spvstats`: one heavy function used five
// times, once inlined by slangc ([ForceInline]) and once as real calls
// ([noinline]), and a small entry point that uses neither. `spvstats` must
// name the heavy function as the largest contributor of e_inlined (with
// debug info) and of e_called (5 call paths), and give both entry points
// about the same size after full inlining. e_oneline makes the five inlined
// calls on one source line, which slangc's debug info records as one.

RWStructuredBuffer<uint> o;

uint mixRound(uint x)
{
    x ^= x >> 15; x *= 0x2c1b3c6du; x ^= x >> 12; x *= 0x297a2d39u; x ^= x >> 15;
    return x;
}

#define R(k) a = (a ^ (a >> 15)) * (0x2c1b3c6du + k##u); a ^= (a << 7) | (a >> 25);
#define HEAVY_BODY                                                         \
    uint a = x;                                                            \
    R(1) R(2) R(3) R(4) R(5) R(6) R(7) R(8)                                \
    R(9) R(10) R(11) R(12) R(13) R(14) R(15) R(16)                         \
    return a;

[ForceInline] uint heavyInlined(uint x) { HEAVY_BODY }
[noinline] uint heavyCalled(uint x) { HEAVY_BODY }

[shader("compute")]
[numthreads(64, 1, 1)]
void e_inlined(uint3 id : SV_DispatchThreadID)
{
    uint x = id.x;
    uint s = heavyInlined(x);
    s ^= heavyInlined(x * 3u);
    s ^= heavyInlined(x * 5u);
    s ^= heavyInlined(x * 7u);
    s ^= heavyInlined(x * 11u);
    o[x] = s;
}

[shader("compute")]
[numthreads(64, 1, 1)]
void e_oneline(uint3 id : SV_DispatchThreadID)
{
    uint x = id.x;
    o[x] = heavyInlined(x) ^ heavyInlined(x * 3u) ^ heavyInlined(x * 5u) ^ heavyInlined(x * 7u) ^ heavyInlined(x * 11u);
}

[shader("compute")]
[numthreads(64, 1, 1)]
void e_called(uint3 id : SV_DispatchThreadID)
{
    uint x = id.x;
    uint s = heavyCalled(x);
    s ^= heavyCalled(x * 3u);
    s ^= heavyCalled(x * 5u);
    s ^= heavyCalled(x * 7u);
    s ^= heavyCalled(x * 11u);
    o[x] = s;
}

[shader("compute")]
[numthreads(64, 1, 1)]
void e_small(uint3 id : SV_DispatchThreadID)
{
    o[id.x] = mixRound(id.x);
}
