namespace BitExact;

/// <summary>
/// Tiny SPIR-V scanner: counts contractible float instructions (OpFAdd, OpFSub,
/// OpFMul, OpVectorTimesScalar, OpDot) and how many carry the NoContraction
/// decoration. A module meant for bit-exact work should report full coverage.
/// </summary>
public sealed record SpirvInfo(uint Version, int FloatOps, int NoContractionOnFloatOps, int NoContractionTotal,
    bool DenormPreserve32, bool DenormFlushToZero32, IReadOnlyList<string> EntryPoints)
{
    public bool FullyNoContraction => FloatOps == NoContractionOnFloatOps;
    public string VersionString => $"{(Version >> 16) & 0xFF}.{(Version >> 8) & 0xFF}";

    const uint OpEntryPoint = 15, OpExecutionMode = 16, OpDecorate = 71;
    const uint OpFAdd = 129, OpFSub = 131, OpFMul = 133, OpVectorTimesScalar = 142, OpDot = 148;
    const uint DecorationNoContraction = 42;
    const uint ExecModeDenormPreserve = 4459, ExecModeDenormFlushToZero = 4460;

    public static SpirvInfo Parse(byte[] bytes)
    {
        var w = new uint[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, w, 0, w.Length * 4);
        if (w.Length < 5 || w[0] != 0x07230203) throw new InvalidDataException("not SPIR-V");
        var noContraction = new HashSet<uint>();
        var floatResults = new List<uint>();
        var entries = new List<string>();
        bool dp = false, ftz = false;
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, count = w[i] >> 16;
            if (count == 0) break;
            switch (op)
            {
                case OpDecorate when w[i + 2] == DecorationNoContraction:
                    noContraction.Add(w[i + 1]);
                    break;
                case OpFAdd or OpFSub or OpFMul or OpVectorTimesScalar or OpDot:
                    floatResults.Add(w[i + 2]);
                    break;
                case OpEntryPoint:
                    entries.Add(ReadString(w, i + 3, (int)count - 3));
                    break;
                case OpExecutionMode when count >= 4 && w[i + 3] == 32:
                    if (w[i + 2] == ExecModeDenormPreserve) dp = true;
                    if (w[i + 2] == ExecModeDenormFlushToZero) ftz = true;
                    break;
            }
            i += (int)count;
        }
        int covered = floatResults.Count(noContraction.Contains);
        return new SpirvInfo(w[1], floatResults.Count, covered, noContraction.Count, dp, ftz, entries);
    }

    static string ReadString(uint[] w, int start, int maxWords)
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
