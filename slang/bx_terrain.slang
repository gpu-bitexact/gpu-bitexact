// Per-cell operators of the terrain pipeline, shared by the GPU kernels
// (shaders/terrain.slang, tiles in shared memory) and the Slang CPU build
// (shaders/cpu/bx_cpu.slang, in-place sweeps over rows). Every relaxation is
// a monotone operator with a unique fixed point and exact arithmetic, so any
// schedule that runs it to convergence gives the same bits.
//
// Neighbour k = 0..7 in a fixed order; `valid` has bit k set when neighbour k
// is on the map.
module bx_terrain;

import bx_noise;                                        // ftz()

public static const uint INF = 0xFFFFFFFFu;

// Order-preserving keys: uint order equals float order, -0 < +0.
public uint hkey(uint bits) { return bits ^ ((bits & 0x80000000u) != 0u ? 0xFFFFFFFFu : 0x80000000u); }
public uint unkey(uint k) { return k ^ ((k & 0x80000000u) != 0u ? 0x80000000u : 0xFFFFFFFFu); }

public int ndx(int k) { return k == 0 ? 1 : k == 1 ? -1 : k == 4 || k == 6 ? 1 : k == 5 || k == 7 ? -1 : 0; }
public int ndy(int k) { return k == 2 ? 1 : k == 3 ? -1 : k == 4 || k == 5 ? 1 : k == 6 || k == 7 ? -1 : 0; }

// Height map of the examples: 8-octave fixed-point fBm, 64 cells per noise unit.
public float exampleHeight(uint x, uint y)
{
    return fbm3Q(int(x >> 6u), int(y >> 6u), 0, (x & 63u) << 10u, (y & 63u) << 10u, 0u, 0xF10Au, 8u);
}

// One update of cell gi. mode 0: fill (aux = h key, values = W keys);
// 1: flat distance (aux = W key); 2: flat label (aux = W key);
// 3: drainage area (aux = receiver index).
public uint relaxCell(uint mode, uint cur, uint aux, uint gi, bool edge, uint valid, uint nv[8], uint na[8])
{
    if (mode == 0u)
    {
        if (edge)
            return cur;                                 // map edge: W = h, fixed
        uint m = INF;
        for (int k = 0; k < 8; k++)
            if ((valid & (1u << uint(k))) != 0u)
                m = min(m, nv[k]);
        return min(cur, max(aux, m));
    }
    if (mode == 3u)
    {
        uint a = 1u;
        for (int k = 0; k < 8; k++)
            if ((valid & (1u << uint(k))) != 0u && na[k] == gi)
                a += nv[k];
        return a;
    }
    bool source = edge;
    uint m = cur;
    for (int k = 0; k < 8; k++)
    {
        if ((valid & (1u << uint(k))) == 0u)
            continue;
        if (na[k] < aux)
            source = true;
        if (na[k] == aux)
            m = min(m, mode == 1u ? (nv[k] == INF ? INF : nv[k] + 1u) : nv[k]);
    }
    if (mode == 1u && source)
        return 0u;
    return m;
}

// Receiver on the filled surface: steepest drop of W (diagonals scaled by
// 1/sqrt(2), first neighbour wins ties), else on a flat one step towards the
// drain; returns (receiver, exit pointer). `none` marks "off the map".
public uint2 receiverCell(uint wc, uint dc, uint ci, uint valid, uint nw[8], uint nd[8], uint nidx[8], uint none)
{
    float hc = asfloat(unkey(wc));
    float best = 0.0f;
    uint rcv = none;
    uint flat = none;
    for (int k = 0; k < 8; k++)
    {
        if ((valid & (1u << uint(k))) == 0u)
            continue;
        if (nw[k] < wc)
        {
            // ftz: a difference below 2^-126 is +0 on every device
            float drop = ftz(hc - asfloat(unkey(nw[k])));
            if (k >= 4)
                drop = ftz(drop * asfloat(0x3F3504F3u));
            if (drop > best || rcv == none)
            {
                best = drop;
                rcv = nidx[k];
            }
        }
        else if (nw[k] == wc && flat == none && dc != 0u && nd[k] == dc - 1u)
            flat = nidx[k];
    }
    if (rcv == none && dc != 0u)
        rcv = flat;
    return uint2(rcv, dc == 0u ? ci : rcv);
}
