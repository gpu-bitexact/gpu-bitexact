namespace BitExact;

/// <summary>
/// One function's share of an entry point's code after full inlining.
/// </summary>
/// <param name="Name">The function's name (OpName for a called function; the debug info's name and source line for inlined code).</param>
/// <param name="Inlined">
/// False: a function the module still calls. <see cref="Copies"/> is its
/// number of call paths from the entry point, the copies a driver makes when
/// it inlines every call; <see cref="Words"/> is copies times its body as
/// compiled (with whatever the compiler inlined into it).
/// True: code the compiler inlined, found through the debug info.
/// <see cref="Words"/> is every code instruction whose innermost debug scope
/// is this function (its own source, not its inlined callees), times the
/// call paths to the function it sits in. <see cref="Copies"/> counts
/// distinct DebugInlinedAt records the same way: a lower bound, because
/// slangc gives calls on one source line one record.
/// </param>
/// <param name="Copies">Copies in the entry point after full inlining (see <paramref name="Inlined"/>).</param>
/// <param name="Words">Code words of all copies (see <paramref name="Inlined"/>).</param>
public sealed record SpirvFunctionShare(string Name, bool Inlined, double Copies, double Words);

/// <summary>Sizes of one entry point. Every size is in 32-bit words of code (no debug instructions).</summary>
/// <param name="Name">The entry point's name.</param>
/// <param name="Functions">Functions reachable through OpFunctionCall, the entry itself included.</param>
/// <param name="CallSites">OpFunctionCall instructions in those functions.</param>
/// <param name="ReachableWords">Module-level code (types, constants, decorations, globals; shared by every entry point) plus each reachable function once.</param>
/// <param name="FlatWords">Module-level code plus each reachable function times its number of call paths from the entry: the size after a driver inlines every call, which is what most drivers do.</param>
/// <param name="Shares">The largest contributors to <see cref="FlatWords"/>, largest first. A function listed is used more than once, or is inlined code found through the debug info.</param>
public sealed record SpirvEntryStats(string Name, int Functions, int CallSites, long ReachableWords, double FlatWords, IReadOnlyList<SpirvFunctionShare> Shares)
{
    /// <summary><see cref="FlatWords"/> in bytes.</summary>
    public double FlatBytes => 4 * FlatWords;
}

/// <summary>
/// Size of a compute module per entry point, and which functions make it
/// large.
/// <para>Why: drivers compile one entry point at a time and usually inline
/// every call, so the size that matters is the entry point's after full
/// inlining. A large one makes pipeline creation slow and has crashed a
/// driver (RULES.md §13). The usual cause is a large function called, or
/// inlined, several times.</para>
/// <para>Code words exclude every debug instruction (OpLine, OpNoLine,
/// OpString, OpSource*, OpName, OpMemberName, OpModuleProcessed, the
/// NonSemantic.* extended instructions and the extension that allows them)
/// and every constant or OpUndef that only debug instructions use. A build
/// with -g then measures the same as one without, as long as the compiler
/// made the same code.</para>
/// <para>Inlined code is attributed through NonSemantic.Shader.DebugInfo.100:
/// each code instruction belongs to the function of its innermost
/// DebugScope (lexical blocks resolved to their function).</para>
/// </summary>
public sealed record SpirvStats(long FileWords, long CodeWords, long ModuleLevelWords, bool HasDebugInfo, IReadOnlyList<SpirvEntryStats> Entries)
{
    const uint OpUndef = 1, OpSourceContinued = 2, OpSource = 3, OpSourceExtension = 4, OpName = 5, OpMemberName = 6, OpString = 7,
        OpLine = 8, OpExtension = 10, OpExtInstImport = 11, OpExtInst = 12, OpEntryPoint = 15, OpConstantTrue = 41, OpConstantFalse = 42,
        OpConstant = 43, OpConstantComposite = 44, OpConstantNull = 46, OpFunction = 54, OpFunctionEnd = 56, OpFunctionCall = 57,
        OpNoLine = 317, OpModuleProcessed = 330;
    // NonSemantic.Shader.DebugInfo.100 instruction numbers
    const uint DebugFunction = 20, DebugLexicalBlock = 21, DebugLexicalBlockDiscriminator = 22, DebugScope = 23,
        DebugNoScope = 24, DebugInlinedAt = 25;

    /// <summary>
    /// The module without the instructions that <see cref="SpirvStats"/> does not count
    /// as code (debug instructions, and constants only they use): the same code, as a
    /// build without debug info would have it, up to instruction ids.
    /// </summary>
    public static byte[] CodeOnly(byte[] spirv)
    {
        var (w, at, debugOnly, _, _, _) = Scan(spirv);
        var o = new List<uint>(w.Length);
        o.AddRange(w.AsSpan(0, 5).ToArray());
        for (int k = 0; k < at.Count; k++)
            if (!debugOnly[k]) o.AddRange(w.AsSpan(at[k], (int)(w[at[k]] >> 16)).ToArray());
        var b = new byte[o.Count * 4];
        Buffer.BlockCopy(o.ToArray(), 0, b, 0, b.Length);
        return b;
    }

    /// <summary>Scans a module. <paramref name="top"/> limits the contributors kept per entry point.</summary>
    public static SpirvStats Parse(byte[] spirv, int top = 8)
    {
        var (w, at, debugOnlyMask, strings, names, debugSet) = Scan(spirv);
        var index = new Dictionary<int, int>(at.Count);
        for (int k = 0; k < at.Count; k++) index[at[k]] = k;
        bool DebugOnly(int i) => debugOnlyMask[index[i]];
        uint Op(int i) => w[i] & 0xFFFF;
        int Len(int i) => (int)(w[i] >> 16);
        return Analyse(w, at, DebugOnly, Op, Len, strings, names, debugSet, top);
    }

    static (uint[] W, List<int> At, bool[] DebugOnly, Dictionary<uint, string> Strings, Dictionary<uint, string> Names, uint DebugSet) Scan(byte[] spirv)
    {
        if (spirv.Length % 4 != 0 || spirv.Length < 20) throw new InvalidDataException("not SPIR-V");
        var w = new uint[spirv.Length / 4];
        Buffer.BlockCopy(spirv, 0, w, 0, spirv.Length);
        if (w[0] != 0x07230203) throw new InvalidDataException("not SPIR-V (or big-endian)");
        var at = new List<int>();
        for (int i = 5; i < w.Length;)
        {
            int n = (int)(w[i] >> 16);
            if (n == 0 || i + n > w.Length) throw new InvalidDataException("truncated instruction");
            at.Add(i);
            i += n;
        }
        uint Op(int i) => w[i] & 0xFFFF;
        int Len(int i) => (int)(w[i] >> 16);
        static bool IsValue(uint op) => op is OpUndef or OpConstantTrue or OpConstantFalse or OpConstant or OpConstantComposite or OpConstantNull;

        // Pass 1: names, extended instruction sets, debug-only instructions.
        var strings = new Dictionary<uint, string>();
        var names = new Dictionary<uint, string>();
        var nonSemantic = new HashSet<uint>();
        uint debugSet = 0;
        foreach (int i in at)
            switch (Op(i))
            {
                case OpString: strings[w[i + 1]] = Str(w, i + 2, Len(i) - 2); break;
                case OpName: names[w[i + 1]] = Str(w, i + 2, Len(i) - 2); break;
                case OpExtInstImport:
                    {
                        string set = Str(w, i + 2, Len(i) - 2);
                        if (set.StartsWith("NonSemantic.")) nonSemantic.Add(w[i + 1]);
                        if (set == "NonSemantic.Shader.DebugInfo.100") debugSet = w[i + 1];
                        break;
                    }
            }
        bool IsDebug(int i)
        {
            uint op = Op(i);
            return op is OpSourceContinued or OpSource or OpSourceExtension or OpName or OpMemberName or OpString or OpLine
                or OpNoLine or OpModuleProcessed
                || (op == OpExtInst && nonSemantic.Contains(w[i + 3]))
                || (op == OpExtInstImport && nonSemantic.Contains(w[i + 1]))
                || (op == OpExtension && Str(w, i + 1, Len(i) - 1) == "SPV_KHR_non_semantic_info");
        }
        // Ids that code instructions use. Known literal operands are skipped; any other
        // literal that happens to equal a constant's id only keeps that constant counted.
        var used = new HashSet<uint>();
        foreach (int i in at)
            if (!IsDebug(i))
            {
                uint op = Op(i);
                if (op is 10 or 11 or 14 or 15 or 17) continue;   // OpExtension, OpExtInstImport, OpMemoryModel, OpEntryPoint, OpCapability
                for (int k = 1; k < Len(i); k++)
                    if (!(k == 2 && IsValue(op)) && !Literal(op, k)) used.Add(w[i + k]);
            }
        var mask = at.Select(i => IsDebug(i) || (IsValue(Op(i)) && !used.Contains(w[i + 2]))).ToArray();
        return (w, at, mask, strings, names, debugSet);
    }

    static SpirvStats Analyse(uint[] w, List<int> at, Func<int, bool> DebugOnly, Func<int, uint> Op, Func<int, int> Len,
        Dictionary<uint, string> strings, Dictionary<uint, string> names, uint debugSet, int top)
    {
        // Functions, calls, debug scopes.
        var entries = new List<(uint Fn, string Name)>();
        var scopeParent = new Dictionary<uint, uint>();
        var debugFn = new Dictionary<uint, (uint Name, uint Line)>();
        var constants = new Dictionary<uint, uint>();
        var fnWords = new Dictionary<uint, long>();
        var fnCalls = new Dictionary<uint, List<uint>>();
        var fnInlined = new Dictionary<uint, Dictionary<uint, (HashSet<uint> Sites, long Words)>>();
        long codeWords = 0, moduleWords = 0;
        uint cur = 0, curScope = 0, curAt = 0;
        foreach (int i in at)
        {
            uint op = Op(i);
            int n = Len(i);
            switch (op)
            {
                case OpConstant when n == 4: constants[w[i + 2]] = w[i + 3]; break;
                case OpEntryPoint: entries.Add((w[i + 2], Str(w, i + 3, n - 3))); break;
                case OpFunction:
                    cur = w[i + 2]; fnWords[cur] = 0; fnCalls[cur] = new(); fnInlined[cur] = new();
                    curScope = 0; curAt = 0;
                    break;
                case OpFunctionCall: fnCalls[cur].Add(w[i + 3]); break;
                case OpExtInst when debugSet != 0 && w[i + 3] == debugSet:
                    switch (w[i + 4])
                    {
                        case DebugFunction: debugFn[w[i + 2]] = (w[i + 5], w[i + 8]); scopeParent[w[i + 2]] = 0; break;
                        case DebugLexicalBlock: scopeParent[w[i + 2]] = w[i + 8]; break;
                        case DebugLexicalBlockDiscriminator: scopeParent[w[i + 2]] = w[i + 7]; break;
                        case DebugScope: curScope = w[i + 5]; curAt = n > 6 ? w[i + 6] : 0; break;
                        case DebugNoScope: curScope = 0; curAt = 0; break;
                    }
                    break;
            }
            if (!DebugOnly(i))
            {
                codeWords += n;
                if (cur == 0) moduleWords += n;
                else
                {
                    fnWords[cur] += n;
                    if (curAt != 0)
                    {
                        uint f = FnOf(curScope);
                        var d = fnInlined[cur];
                        if (!d.TryGetValue(f, out var x)) d[f] = x = (new HashSet<uint>(), 0);
                        x.Sites.Add(curAt);
                        d[f] = (x.Sites, x.Words + n);
                    }
                }
            }
            if (op == OpFunctionEnd) cur = 0;
        }

        uint FnOf(uint scope)
        {
            for (int guard = 0; guard < 10000 && scopeParent.TryGetValue(scope, out var p) && p != 0; guard++) scope = p;
            return scope;
        }
        string DebugName(uint fn) => debugFn.TryGetValue(fn, out var f)
            ? $"{strings.GetValueOrDefault(f.Name, $"%{fn}")} (line {constants.GetValueOrDefault(f.Line)})" : $"%{fn}";

        var result = new List<SpirvEntryStats>();
        foreach (var (entryFn, entryName) in entries)
        {
            // call paths from the entry point to every function (the call graph is acyclic in valid SPIR-V)
            var order = new List<uint>();
            var seen = new HashSet<uint>();
            void Visit(uint f)
            {
                if (!seen.Add(f)) return;
                foreach (var c in fnCalls.GetValueOrDefault(f) ?? []) Visit(c);
                order.Add(f);
            }
            Visit(entryFn);
            order.Reverse();   // callers before callees
            var paths = new Dictionary<uint, double> { [entryFn] = 1 };
            foreach (var f in order)
                foreach (var c in fnCalls.GetValueOrDefault(f) ?? [])
                    paths[c] = paths.GetValueOrDefault(c) + paths.GetValueOrDefault(f);
            long reach = moduleWords + order.Sum(f => fnWords.GetValueOrDefault(f));
            double flat = moduleWords + order.Sum(f => paths[f] * fnWords.GetValueOrDefault(f));
            int calls = order.Sum(f => fnCalls.GetValueOrDefault(f)?.Count ?? 0);

            var shares = new List<SpirvFunctionShare>();
            foreach (var f in order)
                if (f != entryFn && paths[f] > 1)
                    shares.Add(new SpirvFunctionShare(names.GetValueOrDefault(f, $"%{f}"), false, paths[f], paths[f] * fnWords.GetValueOrDefault(f)));
            var inl = new Dictionary<uint, (double Copies, double Words)>();
            foreach (var f in order)
                foreach (var (g, x) in fnInlined.GetValueOrDefault(f) ?? [])
                {
                    var y = inl.GetValueOrDefault(g);
                    inl[g] = (y.Copies + paths[f] * x.Sites.Count, y.Words + paths[f] * x.Words);
                }
            foreach (var (g, x) in inl) shares.Add(new SpirvFunctionShare(DebugName(g), true, x.Copies, x.Words));
            result.Add(new SpirvEntryStats(entryName, order.Count, calls, reach, flat,
                shares.OrderByDescending(s => s.Words).ThenBy(s => s.Name, StringComparer.Ordinal).Take(top).ToArray()));
        }
        return new SpirvStats(w.Length, codeWords, moduleWords, debugSet != 0, result);
    }

    /// <summary>Word <paramref name="k"/> of instruction <paramref name="op"/> is a literal, not an id (the common cases only).</summary>
    static bool Literal(uint op, int k) => op switch
    {
        12 => k == 4,                    // OpExtInst: instruction number
        16 => k >= 2,                    // OpExecutionMode
        21 or 22 => k >= 2,              // OpTypeInt, OpTypeFloat
        23 or 24 => k == 3,              // OpTypeVector, OpTypeMatrix: count
        32 => k == 2,                    // OpTypePointer: storage class
        43 or 50 => k >= 3,              // OpConstant, OpSpecConstant: value
        54 => k == 3,                    // OpFunction: function control
        59 => k == 3,                    // OpVariable: storage class
        61 => k >= 4,                    // OpLoad: memory operands
        62 => k >= 3,                    // OpStore: memory operands
        71 => k >= 2,                    // OpDecorate: decoration and literal operands
        72 => k >= 2,                    // OpMemberDecorate
        79 => k >= 5,                    // OpVectorShuffle: components
        81 => k >= 4,                    // OpCompositeExtract: indexes
        82 => k >= 5,                    // OpCompositeInsert: indexes
        246 => k >= 3,                   // OpLoopMerge: loop control
        247 => k == 2,                   // OpSelectionMerge: selection control
        250 => k >= 4,                   // OpBranchConditional: weights
        251 => k >= 3 && k % 2 == 1,     // OpSwitch: case values (32-bit selectors)
        _ => false,
    };

    static string Str(uint[] w, int start, int maxWords)
    {
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < maxWords; k++)
            for (int b = 0; b < 4; b++)
            {
                char c = (char)((w[start + k] >> (8 * b)) & 0xFF);
                if (c == '\0') return sb.ToString();
                sb.Append(c);
            }
        return sb.ToString();
    }
}
