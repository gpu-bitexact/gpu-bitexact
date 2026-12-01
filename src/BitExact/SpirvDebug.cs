namespace BitExact;

/// <summary>What <see cref="SpirvDebug.PoisonLocals"/> writes into uninitialised locals.</summary>
public enum PoisonPattern
{
    /// <summary>All bits zero; bools false.</summary>
    Zero,
    /// <summary>0xA5A5A5A5 in every 32-bit word; bools true.</summary>
    A5,
    /// <summary>Floats 0x7FC0DEAD (a quiet NaN), integers 0x7FFFFFFF; bools true.</summary>
    NaN,
}

/// <summary>A loop that <see cref="SpirvDebug.AddLoopWatchdog"/> instrumented: its
/// number in the counter buffer, its function and its header block.</summary>
public sealed record WatchedLoop(int Index, uint Function, uint Header);

/// <summary>
/// Instrumentation of compute modules for testing (not for shipping):
/// filling uninitialised locals with a pattern, so that a result that depends
/// on them changes, and a loop watchdog, so that a runaway loop ends and says
/// which one it was instead of hanging the GPU.
/// <para>RULES.md §12: a kernel's results must not change when its locals are
/// poisoned. Uninitialised values are undefined in SPIR-V; two drivers may give
/// them different values, or one driver different values in different builds.</para>
/// </summary>
public static class SpirvDebug
{
    const uint OpExtension = 10, OpEntryPoint = 15, OpTypeBool = 20, OpTypeInt = 21, OpTypeFloat = 22, OpTypeVector = 23,
        OpTypeMatrix = 24, OpTypeArray = 28, OpTypeRuntimeArray = 29, OpTypeStruct = 30, OpTypePointer = 32,
        OpConstantTrue = 41, OpConstantFalse = 42, OpConstant = 43, OpConstantComposite = 44,
        OpFunction = 54, OpFunctionParameter = 55, OpFunctionEnd = 56, OpVariable = 59, OpLoad = 61, OpStore = 62,
        OpAccessChain = 65, OpIAdd = 128, OpLogicalOr = 166, OpLogicalAnd = 167, OpLogicalNot = 168, OpSelect = 169,
        OpIEqual = 170, OpULessThan = 176, OpLoopMerge = 246, OpSelectionMerge = 247, OpLabel = 248, OpBranch = 249,
        OpBranchConditional = 250, OpSwitch = 251;
    const uint ScFunction = 7, ScStorageBuffer = 12;

    sealed class Module
    {
        public uint[] Header = [];
        public List<uint[]> Ins = new();
        public uint Bound { get => Header[3]; set => Header[3] = value; }
        public uint New() => Header[3]++;
        public static uint Op(uint[] x) => x[0] & 0xFFFF;
        public static uint[] Mk(uint op, params uint[] ops) { var r = new uint[ops.Length + 1]; r[0] = ((uint)r.Length << 16) | op; ops.CopyTo(r, 1); return r; }

        public static Module Parse(byte[] spirv)
        {
            if (spirv.Length % 4 != 0 || spirv.Length < 20) throw new InvalidDataException("not SPIR-V");
            var w = new uint[spirv.Length / 4];
            Buffer.BlockCopy(spirv, 0, w, 0, spirv.Length);
            if (w[0] != 0x07230203) throw new InvalidDataException("not SPIR-V (or big-endian)");
            var m = new Module { Header = w[..5] };
            for (int i = 5; i < w.Length;)
            {
                int n = (int)(w[i] >> 16);
                if (n == 0 || i + n > w.Length) throw new InvalidDataException("truncated instruction");
                m.Ins.Add(w[i..(i + n)]);
                i += n;
            }
            return m;
        }

        public byte[] Bytes()
        {
            var all = new List<uint>(Header);
            foreach (var x in Ins) all.AddRange(x);
            var b = new byte[all.Count * 4];
            Buffer.BlockCopy(all.ToArray(), 0, b, 0, b.Length);
            return b;
        }

        public int FirstFunction => Ins.FindIndex(x => Op(x) == OpFunction);

        /// <summary>An existing 32-bit unsigned int / bool type, or a new one inserted before the first function.</summary>
        public uint TypeId(uint op, Func<uint[], bool> match, Func<uint, uint[]> make)
        {
            var t = Ins.FirstOrDefault(x => Op(x) == op && match(x));
            if (t is not null) return t[1];
            uint id = New();
            Ins.Insert(FirstFunction, make(id));
            return id;
        }
    }

    /// <summary>
    /// Returns the module with an OpStore of <paramref name="pattern"/> into every
    /// Function-storage OpVariable that has no initializer, at the start of its
    /// function, and every OpUndef replaced by the pattern. Variables of types
    /// that cannot be written as a constant (images, pointers) are left alone.
    /// The number of poisoned variables and OpUndefs is returned in
    /// <paramref name="count"/>.
    /// </summary>
    public static byte[] PoisonLocals(byte[] spirv, PoisonPattern pattern, out int count)
    {
        var m = Module.Parse(spirv);
        var types = new Dictionary<uint, uint[]>();
        var ptrs = new Dictionary<uint, uint>();
        var consts = new Dictionary<uint, uint>();
        foreach (var x in m.Ins)
        {
            uint op = Module.Op(x);
            if (op is OpTypeBool or OpTypeInt or OpTypeFloat or OpTypeVector or OpTypeMatrix or OpTypeArray or OpTypeStruct) types[x[1]] = x;
            else if (op == OpTypePointer) ptrs[x[1]] = x[3];
            else if (op == OpConstant && x.Length == 4) consts[x[2]] = x[3];
        }
        var cache = new Dictionary<uint, uint?>();
        var newConsts = new List<uint[]>();
        uint? Value(uint t)
        {
            if (cache.TryGetValue(t, out var c)) return c;
            uint? r = null;
            if (types.TryGetValue(t, out var x))
            {
                uint id;
                switch (Module.Op(x))
                {
                    case OpTypeBool:
                        id = m.New(); newConsts.Add(Module.Mk(pattern == PoisonPattern.Zero ? OpConstantFalse : OpConstantTrue, t, id)); r = id; break;
                    case OpTypeInt:
                        {
                            uint v = pattern switch { PoisonPattern.Zero => 0u, PoisonPattern.A5 => 0xA5A5A5A5u, _ => 0x7FFFFFFFu };
                            id = m.New();
                            newConsts.Add(x[2] == 64 ? Module.Mk(OpConstant, t, id, v, pattern == PoisonPattern.NaN ? 0x7FFFFFFFu : v)
                                        : x[2] == 32 ? Module.Mk(OpConstant, t, id, v) : Module.Mk(OpConstant, t, id, v & ((1u << (int)x[2]) - 1)));
                            r = id; break;
                        }
                    case OpTypeFloat:
                        {
                            id = m.New();
                            if (x[2] == 32) newConsts.Add(Module.Mk(OpConstant, t, id, pattern switch { PoisonPattern.Zero => 0u, PoisonPattern.A5 => 0xA5A5A5A5u, _ => 0x7FC0DEADu }));
                            else if (x[2] == 64) newConsts.Add(pattern switch { PoisonPattern.Zero => Module.Mk(OpConstant, t, id, 0, 0), PoisonPattern.A5 => Module.Mk(OpConstant, t, id, 0xA5A5A5A5u, 0xA5A5A5A5u), _ => Module.Mk(OpConstant, t, id, 0xDEADu, 0x7FF8DEADu) });
                            else newConsts.Add(Module.Mk(OpConstant, t, id, pattern switch { PoisonPattern.Zero => 0u, PoisonPattern.A5 => 0xA5A5u, _ => 0x7E01u }));
                            r = id; break;
                        }
                    case OpTypeVector or OpTypeMatrix:
                        {
                            var e = Value(x[2]);
                            if (e is null) break;
                            id = m.New(); newConsts.Add(Module.Mk(OpConstantComposite, [t, id, .. Enumerable.Repeat(e.Value, (int)x[3])])); r = id; break;
                        }
                    case OpTypeArray:
                        {
                            var e = Value(x[2]);
                            if (e is null || !consts.TryGetValue(x[3], out uint len)) break;
                            id = m.New(); newConsts.Add(Module.Mk(OpConstantComposite, [t, id, .. Enumerable.Repeat(e.Value, (int)len)])); r = id; break;
                        }
                    case OpTypeStruct:
                        {
                            var members = x[2..].Select(Value).ToArray();
                            if (members.Any(v => v is null)) break;
                            id = m.New(); newConsts.Add(Module.Mk(OpConstantComposite, [t, id, .. members.Select(v => v!.Value)])); r = id; break;
                        }
                }
            }
            cache[t] = r;
            return r;
        }

        count = 0;
        const uint OpUndef = 1, OpCopyObject = 83;
        var outIns = new List<uint[]>(m.Ins.Count + 1024);
        bool inFunction = false;
        var globalUndefs = new List<uint[]>();
        for (int k = 0; k < m.Ins.Count; k++)
        {
            var x = m.Ins[k];
            if (Module.Op(x) == OpFunction) inFunction = true;
            else if (Module.Op(x) == OpFunctionEnd) inFunction = false;
            if (Module.Op(x) == OpUndef && Value(x[1]) is uint pv)
            {
                // In a function: a copy of the pattern. At module scope: the pattern's
                // constant under the OpUndef's id, defined after the pattern constants.
                count++;
                if (inFunction) { outIns.Add(Module.Mk(OpCopyObject, x[1], x[2], pv)); continue; }
                var def = newConsts.First(c => c[2] == pv).ToArray();
                def[2] = x[2];
                globalUndefs.Add(def);
                continue;
            }
            outIns.Add(x);
            if (Module.Op(x) != OpLabel || k == 0 || Module.Op(m.Ins[k - 1]) is not (OpFunction or OpFunctionParameter)) continue;
            var vars = new List<uint[]>();
            while (k + 1 < m.Ins.Count && Module.Op(m.Ins[k + 1]) == OpVariable) { vars.Add(m.Ins[++k]); outIns.Add(m.Ins[k]); }
            foreach (var v in vars)
            {
                if (v.Length != 4 || v[3] != ScFunction || !ptrs.TryGetValue(v[1], out uint pointee)) continue;
                var val = Value(pointee);
                if (val is null) continue;
                outIns.Add(Module.Mk(OpStore, v[2], val.Value));
                count++;
            }
        }
        int first = outIns.FindIndex(x => Module.Op(x) == OpFunction);
        outIns.InsertRange(first, newConsts.Concat(globalUndefs));
        m.Ins = outIns;
        return m.Bytes();
    }

    /// <summary>
    /// Returns the module with a loop watchdog: a storage buffer at
    /// (<paramref name="set"/>, <paramref name="binding"/>) of uint words, [0] the
    /// number of back edges taken, [1] one plus the number of the first loop that
    /// tripped (0: none), [2 + i] the back edges of loop i. Every back-edge block
    /// increments [0] and [2 + i]; once [0] reaches <paramref name="limit"/> every
    /// back edge leaves its loop through the merge block instead, so the dispatch
    /// ends (with wrong results) instead of hanging. The buffer needs
    /// 4 × (2 + loops) bytes. Single-thread use is exact; with many threads the
    /// counters race but still stop runaway loops.
    /// <para>Not a guarantee against a hang: control flow that does not pass a
    /// structured back edge (a broken call, a barrier) is not covered.</para>
    /// </summary>
    public static byte[] AddLoopWatchdog(byte[] spirv, uint set, uint binding, uint limit, out IReadOnlyList<WatchedLoop> loops)
    {
        var m = Module.Parse(spirv);
        if (m.Header[1] < 0x00010300 && !m.Ins.Any(x => Module.Op(x) == OpExtension && Str(x, 1) == "SPV_KHR_storage_buffer_storage_class"))
            throw new NotSupportedException("the watchdog needs SPIR-V 1.3 or SPV_KHR_storage_buffer_storage_class");
        uint u32 = m.TypeId(OpTypeInt, x => x[2] == 32 && x[3] == 0, id => Module.Mk(OpTypeInt, id, 32, 0));
        uint boolT = m.TypeId(OpTypeBool, _ => true, id => Module.Mk(OpTypeBool, id));
        var cmap = new Dictionary<uint, uint>();
        var cins = new List<uint[]>();
        uint C(uint v) { if (!cmap.TryGetValue(v, out uint id)) { id = m.New(); cmap[v] = id; cins.Add(Module.Mk(OpConstant, u32, id, v)); } return id; }
        uint rta = m.New(), st = m.New(), pst = m.New(), pu = m.New(), var = m.New();

        // Split functions into blocks.
        var outIns = new List<uint[]>(m.Ins.Count * 2);
        var found = new List<WatchedLoop>();
        int idx = 0;
        for (int k = 0; k < m.Ins.Count;)
        {
            if (Module.Op(m.Ins[k]) != OpFunction) { outIns.Add(m.Ins[k++]); continue; }
            uint fn = m.Ins[k][2];
            int end = m.Ins.FindIndex(k, x => Module.Op(x) == OpFunctionEnd);
            var head = new List<uint[]>();
            var blocks = new List<List<uint[]>>();
            for (int j = k; j < end; j++)
            {
                if (Module.Op(m.Ins[j]) == OpLabel) blocks.Add([m.Ins[j]]);
                else if (blocks.Count == 0) head.Add(m.Ins[j]);
                else blocks[^1].Add(m.Ins[j]);
            }
            for (int b = 0; b < blocks.Count; b++)
            {
                var lm = blocks[b].FirstOrDefault(x => Module.Op(x) == OpLoopMerge);
                if (lm is null) continue;
                uint h = blocks[b][0][1], merge = lm[1];
                int li = idx++;
                found.Add(new WatchedLoop(li, fn, h));
                for (int e = b; e < blocks.Count; e++)
                {
                    var bb = blocks[e];
                    var term = bb[^1];
                    if (!Targets(term).Contains(h)) continue;
                    int pos = bb.Count - 1;
                    if (pos > 0 && Module.Op(bb[pos - 1]) is OpLoopMerge or OpSelectionMerge) pos--;
                    uint p0 = m.New(), t0 = m.New(), t1 = m.New(), pl = m.New(), n0 = m.New(), n1 = m.New(), ok = m.New(),
                         pt = m.New(), wv = m.New(), wz = m.New(), nok = m.New(), setv = m.New(), nw = m.New();
                    var code = new List<uint[]>
                    {
                        Module.Mk(OpAccessChain, pu, p0, var, C(0), C(0)), Module.Mk(OpLoad, u32, t0, p0), Module.Mk(OpIAdd, u32, t1, t0, C(1)), Module.Mk(OpStore, p0, t1),
                        Module.Mk(OpAccessChain, pu, pl, var, C(0), C(2 + (uint)li)), Module.Mk(OpLoad, u32, n0, pl), Module.Mk(OpIAdd, u32, n1, n0, C(1)), Module.Mk(OpStore, pl, n1),
                        Module.Mk(OpULessThan, boolT, ok, t1, C(limit)),
                        Module.Mk(OpAccessChain, pu, pt, var, C(0), C(1)), Module.Mk(OpLoad, u32, wv, pt), Module.Mk(OpIEqual, boolT, wz, wv, C(0)),
                        Module.Mk(OpLogicalNot, boolT, nok, ok), Module.Mk(OpLogicalAnd, boolT, setv, wz, nok),
                        Module.Mk(OpSelect, u32, nw, setv, C((uint)li + 1), wv), Module.Mk(OpStore, pt, nw),
                    };
                    uint[] newTerm;
                    if (Module.Op(term) == OpBranch) newTerm = Module.Mk(OpBranchConditional, ok, h, merge);
                    else if (Module.Op(term) == OpBranchConditional && term[2] == h && term[3] == merge)
                    { uint c = m.New(); code.Add(Module.Mk(OpLogicalAnd, boolT, c, term[1], ok)); newTerm = Module.Mk(OpBranchConditional, c, h, merge); }
                    else if (Module.Op(term) == OpBranchConditional && term[3] == h && term[2] == merge)
                    { uint c = m.New(); code.Add(Module.Mk(OpLogicalOr, boolT, c, term[1], nok)); newTerm = Module.Mk(OpBranchConditional, c, merge, h); }
                    else continue;   // a back edge through a switch: left alone
                    var rest = bb.GetRange(pos, bb.Count - 1 - pos);
                    bb.RemoveRange(pos, bb.Count - pos);
                    bb.AddRange(code); bb.AddRange(rest); bb.Add(newTerm);
                }
            }
            outIns.AddRange(head);
            foreach (var bb in blocks) outIns.AddRange(bb);
            outIns.Add(m.Ins[end]);
            k = end + 1;
        }

        // Types, constants and the variable before the first function; decorations after the last annotation;
        // the variable in every entry point's interface from SPIR-V 1.4 on.
        int first = outIns.FindIndex(x => Module.Op(x) == OpFunction);
        outIns.InsertRange(first, [Module.Mk(OpTypeRuntimeArray, rta, u32), Module.Mk(OpTypeStruct, st, rta), Module.Mk(OpTypePointer, pst, ScStorageBuffer, st),
            Module.Mk(OpTypePointer, pu, ScStorageBuffer, u32), .. cins, Module.Mk(OpVariable, pst, var, ScStorageBuffer)]);
        int lastAnno = outIns.FindLastIndex(first, x => Module.Op(x) is 71 or 72 or 73 or 74 or 332 or 5632 or 5633);
        outIns.InsertRange(lastAnno + 1, [Module.Mk(71, rta, 6, 4), Module.Mk(71, st, 2), Module.Mk(72, st, 0, 35, 0), Module.Mk(71, var, 34, set), Module.Mk(71, var, 33, binding)]);
        if (m.Header[1] >= 0x00010400)
            for (int k = 0; k < outIns.Count; k++)
                if (Module.Op(outIns[k]) == OpEntryPoint) { var e = outIns[k]; outIns[k] = Module.Mk(OpEntryPoint, [.. e[1..], var]); }
        m.Ins = outIns;
        loops = found;
        return m.Bytes();
    }

    static uint[] Targets(uint[] t) => Module.Op(t) switch
    {
        OpBranch => [t[1]],
        OpBranchConditional => [t[2], t[3]],
        OpSwitch => [t[2], .. t.Skip(4).Where((_, i) => i % 2 == 0)],
        _ => [],
    };

    static string Str(uint[] x, int from)
    {
        var bytes = new List<byte>();
        for (int j = from; j < x.Length; j++)
            for (int b = 0; b < 4; b++) { byte c = (byte)(x[j] >> (8 * b)); if (c == 0) return System.Text.Encoding.ASCII.GetString(bytes.ToArray()); bytes.Add(c); }
        return System.Text.Encoding.ASCII.GetString(bytes.ToArray());
    }
}
