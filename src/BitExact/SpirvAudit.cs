namespace BitExact;

/// <summary>A place where the module leaves the bit-exact subset.</summary>
public sealed record AuditFinding(string Function, string What, int Count);

/// <summary>Per-function permission for specific instructions (e.g. the
/// hardware estimate inside softDivFast, whose result is corrected exactly).</summary>
public sealed record AuditExemption(string FunctionPrefix, params string[] Allowed);

public sealed record AuditResult(IReadOnlyList<AuditFinding> Findings, IReadOnlyList<AuditFinding> Exempted, int FunctionsChecked)
{
    public bool Ok => Findings.Count == 0;
    public string Summary => Ok ? $"ok ({FunctionsChecked} functions, {Exempted.Sum(e => e.Count)} exempted instructions)"
        : string.Join("; ", Findings.Select(f => $"{f.Function}: {f.What} ×{f.Count}"));
}

/// <summary>
/// Whitelist audit of a SPIR-V module for bit-exact compute. Everything that
/// produces a float must be one of a short list of instructions that Vulkan
/// defines exactly (add, sub, mul with NoContraction; negate; conversions;
/// selects and data movement; floor, abs and friends). Everything else that
/// can change float bits or depend on scheduling is reported: division and
/// remainders, matrix and dot products, GLSL.std.450 transcendentals, sqrt,
/// FMix, SmoothStep, Fma, FMin/FMax (signed zeros and NaN are left to the
/// implementation), subgroup and group operations, float atomics,
/// RelaxedPrecision, FPFastMathMode / FPFastMathDefault with any flag set.
/// Every checked entry point must also declare the execution mode
/// RoundingModeRTE 32: AMD's LLPC compiler, without any float-controls mode,
/// turned int(floor(x + 0.5)) into a conversion that skips the rounding of
/// x + 0.5 (round 7). scripts/Add-SpirvRte.ps1 adds the mode.
/// Only functions reachable from the given entry points (all, by default) are
/// checked, so a module may carry test kernels that use hardware math.
/// </summary>
public static class SpirvAudit
{
    /// <summary>The hardware estimates inside the library that are corrected exactly.</summary>
    public static readonly AuditExemption[] LibraryExemptions =
    [
        new("hwDivEstimate", "OpFDiv"),
        new("hwSqrtEstimate", "Sqrt"),
    ];

    const uint OpName = 5, OpExtInstImport = 11, OpExtInst = 12, OpEntryPoint = 15, OpExecutionMode = 16,
        OpTypeFloat = 22, OpTypeVector = 23, OpConstant = 43, OpFunction = 54, OpFunctionEnd = 56, OpFunctionCall = 57,
        OpDecorate = 71, OpExecutionModeId = 331;

    // Float-result instructions that are exact by the Vulkan specification.
    static readonly HashSet<uint> AllowedFloat =
    [
        1,                      // OpUndef
        43, 44, 45, 46, 50, 51, 52, // constants, spec constants
        55, 57,                 // OpFunctionParameter, OpFunctionCall (checked through the callee)
        61, 83,                 // OpLoad, OpCopyObject
        77, 78, 79, 80, 81, 82, // vector/composite data movement
        111, 112,               // OpConvertSToF, OpConvertUToF (correctly rounded)
        124,                    // OpBitcast
        127,                    // OpFNegate
        129, 131, 133, 142,     // OpFAdd, OpFSub, OpFMul, OpVectorTimesScalar: need NoContraction
        169, 245,               // OpSelect, OpPhi
    ];
    static readonly HashSet<uint> NeedNoContraction = [129, 131, 133, 142];

    static readonly Dictionary<uint, string> Forbidden = new()
    {
        [136] = "OpFDiv", [138] = "OpSRem", [139] = "OpSMod", [140] = "OpFRem", [141] = "OpFMod",
        [143] = "OpMatrixTimesScalar", [144] = "OpVectorTimesMatrix", [145] = "OpMatrixTimesVector",
        [146] = "OpMatrixTimesMatrix", [147] = "OpOuterProduct", [148] = "OpDot",
        [115] = "OpFConvert", [116] = "OpQuantizeToF16",
        [6035] = "OpAtomicFAddEXT", [5614] = "OpAtomicFMinEXT", [5615] = "OpAtomicFMaxEXT",
        [4427] = "OpFmaKHR", [4431] = "OpGroupNonUniformRotateKHR",
    };

    // GLSL.std.450 instructions that are exact (or integer-only).
    static readonly HashSet<uint> AllowedGlsl = [2, 3, 4, 5, 6, 7, 8, 9, 10, 35, 36, 38, 39, 41, 42, 44, 45, 47, 48, 51, 52, 53, 73, 74, 75];
    static readonly string[] GlslNames =
    [
        "", "Round", "RoundEven", "Trunc", "FAbs", "SAbs", "FSign", "SSign", "Floor", "Ceil", "Fract", "Radians", "Degrees",
        "Sin", "Cos", "Tan", "Asin", "Acos", "Atan", "Sinh", "Cosh", "Tanh", "Asinh", "Acosh", "Atanh", "Atan2", "Pow", "Exp",
        "Log", "Exp2", "Log2", "Sqrt", "InverseSqrt", "Determinant", "MatrixInverse", "Modf", "ModfStruct", "FMin", "UMin",
        "SMin", "FMax", "UMax", "SMax", "FClamp", "UClamp", "SClamp", "FMix", "IMix", "Step", "SmoothStep", "Fma", "Frexp",
        "FrexpStruct", "Ldexp", "PackSnorm4x8", "PackUnorm4x8", "PackSnorm2x16", "PackUnorm2x16", "PackHalf2x16",
        "PackDouble2x32", "UnpackSnorm2x16", "UnpackUnorm2x16", "UnpackHalf2x16", "UnpackSnorm4x8", "UnpackUnorm4x8",
        "UnpackDouble2x32", "Length", "Distance", "Cross", "Normalize", "FaceForward", "Reflect", "Refract", "FindILsb",
        "FindSMsb", "FindUMsb", "InterpolateAtCentroid", "InterpolateAtSample", "InterpolateAtOffset", "NMin", "NMax", "NClamp",
    ];

    public static AuditResult Run(byte[] bytes, IEnumerable<AuditExemption>? exemptions = null, IEnumerable<string>? entryPoints = null)
    {
        var w = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, w, 0, w.Length * 4);
        if (w.Length < 5 || w[0] != 0x07230203) throw new InvalidDataException("not SPIR-V");
        var ex = (exemptions ?? LibraryExemptions).ToList();

        // Pass 1: names, types, constants, decorations, entry points, functions and calls.
        var names = new Dictionary<uint, string>();
        var floatTypes = new HashSet<uint>();
        var constants = new Dictionary<uint, uint>();
        var noContraction = new HashSet<uint>();
        var global = new List<AuditFinding>();
        var entries = new Dictionary<string, uint>();
        var calls = new Dictionary<uint, HashSet<uint>>();
        uint glsl = uint.MaxValue, current = 0;
        var fmDefault = new List<uint>();
        var rte = new HashSet<uint>();
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (n == 0) break;
            switch (op)
            {
                case OpName: names[w[i + 1]] = Str(w, i + 2, (int)n - 2); break;
                case OpExtInstImport: if (Str(w, i + 2, (int)n - 2) == "GLSL.std.450") glsl = w[i + 1]; break;
                case OpEntryPoint: entries[Str(w, i + 3, (int)n - 3)] = w[i + 2]; break;
                case OpTypeFloat: floatTypes.Add(w[i + 1]); break;
                case OpTypeVector when floatTypes.Contains(w[i + 2]): floatTypes.Add(w[i + 1]); break;
                case OpConstant when n == 4: constants[w[i + 2]] = w[i + 3]; break;
                case OpDecorate:
                    uint dec = w[i + 2];
                    if (dec == 42) noContraction.Add(w[i + 1]);
                    else if (dec == 0) global.Add(new("(module)", "RelaxedPrecision", 1));
                    else if (dec == 40 && n >= 4 && w[i + 3] != 0) global.Add(new("(module)", $"FPFastMathMode 0x{w[i + 3]:X}", 1));
                    break;
                case OpExecutionMode when n >= 4 && w[i + 2] == 4462 && w[i + 3] == 32:   // RoundingModeRTE 32
                    rte.Add(w[i + 1]);
                    break;
                case OpExecutionMode when n >= 3 && w[i + 2] == 6028:
                case OpExecutionModeId when n >= 3 && w[i + 2] == 6028:
                    if (n >= 5) fmDefault.Add(w[i + 4]);
                    break;
                case OpFunction: current = w[i + 2]; calls[current] = []; break;
                case OpFunctionCall: calls[current].Add(w[i + 3]); break;
                case OpFunctionEnd: current = 0; break;
            }
            i += (int)n;
        }
        foreach (var maskId in fmDefault)
            if (!constants.TryGetValue(maskId, out var m) || m != 0)
                global.Add(new("(module)", "FPFastMathDefault with flags", 1));

        // Reachable functions.
        var roots = entryPoints is null ? entries.Values : entryPoints.Where(entries.ContainsKey).Select(e => entries[e]);
        foreach (var (name, id) in entries)
            if (roots.Contains(id) && !rte.Contains(id))
                global.Add(new(name, "no RoundingModeRTE 32 execution mode", 1));
        var reach = new HashSet<uint>();
        var stack = new Stack<uint>(roots);
        while (stack.Count > 0)
        {
            uint f = stack.Pop();
            if (!reach.Add(f)) continue;
            if (calls.TryGetValue(f, out var cs)) foreach (var c in cs) stack.Push(c);
        }

        // Pass 2: instructions inside reachable functions.
        var found = new Dictionary<(string, string), int>();
        var exempted = new Dictionary<(string, string), int>();
        void Hit(uint fn, string what)
        {
            string name = names.TryGetValue(fn, out var s) ? s : $"%{fn}";
            bool ok = ex.Any(e => name.StartsWith(e.FunctionPrefix, StringComparison.Ordinal) && e.Allowed.Contains(what));
            var d = ok ? exempted : found;
            d[(name, what)] = d.GetValueOrDefault((name, what)) + 1;
        }
        current = 0;
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (n == 0) break;
            if (op == OpFunction) current = w[i + 2];
            else if (op == OpFunctionEnd) current = 0;
            else if (current != 0 && reach.Contains(current))
            {
                if (Forbidden.TryGetValue(op, out var fname)) Hit(current, fname);
                else if ((op >= 333 && op <= 366) || (op >= 261 && op <= 271)) Hit(current, $"group/subgroup op {op}");
                else if (op == OpExtInst && n >= 5)
                {
                    uint set = w[i + 3], inst = w[i + 4];
                    if (set != glsl) Hit(current, $"extended instruction set {set}");
                    else if (!AllowedGlsl.Contains(inst)) Hit(current, inst < GlslNames.Length ? GlslNames[inst] : $"GLSL.std.450 {inst}");
                }
                else if (n >= 3 && floatTypes.Contains(w[i + 1]) && op != OpExtInst)
                {
                    if (!AllowedFloat.Contains(op)) Hit(current, $"unlisted float instruction {op}");
                    else if (NeedNoContraction.Contains(op) && !noContraction.Contains(w[i + 2])) Hit(current, "float op without NoContraction");
                }
            }
            i += (int)n;
        }
        var findings = global.Concat(found.Select(kv => new AuditFinding(kv.Key.Item1, kv.Key.Item2, kv.Value))).ToList();
        return new AuditResult(findings, exempted.Select(kv => new AuditFinding(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToList(), reach.Count);
    }

    static string Str(uint[] w, int start, int maxWords)
    {
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < maxWords && start + k < w.Length; k++)
            for (int b = 0; b < 4; b++)
            {
                char c = (char)((w[start + k] >> (8 * b)) & 0xFF);
                if (c == '\0') return sb.ToString();
                sb.Append(c);
            }
        return sb.ToString();
    }
}
