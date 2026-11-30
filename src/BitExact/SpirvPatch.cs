namespace BitExact;

/// <summary>
/// Post-processing of SPIR-V modules for bit-exact compute.
/// </summary>
public static class SpirvPatch
{
    const uint OpExtension = 10, OpCapability = 17, OpEntryPoint = 15, OpExecutionMode = 16, OpExecutionModeId = 331;
    const uint CapRoundingModeRte = 4467, ModeRoundingModeRte = 4462;
    const uint CapDenormPreserve = 4464, ModeDenormPreserve = 4459;

    /// <summary>
    /// Returns the module with <c>OpExecutionMode %entry RoundingModeRTE 32</c> on
    /// every entry point, the capability RoundingModeRTE, and below SPIR-V 1.4
    /// <c>OpExtension "SPV_KHR_float_controls"</c>. Entry points that already
    /// declare it are left alone; a module that needs nothing is returned
    /// unchanged. The same transformation as scripts/Add-SpirvRte.ps1.
    /// <para>Why (RULES.md §2): with no float-controls execution mode, AMD's LLPC
    /// compiler evaluated int(floor(x + 0.5)) without rounding x + 0.5. slangc
    /// and the Slang API have no option for the rounding mode, so the module is
    /// patched after compilation. The device must report
    /// shaderRoundingModeRTEFloat32.</para>
    /// </summary>
    public static byte[] AddRoundingModeRte(byte[] spirv) => AddFloatMode(spirv, CapRoundingModeRte, ModeRoundingModeRte);

    /// <summary>
    /// Returns the module with <c>OpExecutionMode %entry DenormPreserve 32</c> on
    /// every entry point and the capability DenormPreserve (plus the extension
    /// below SPIR-V 1.4), in the same way as <see cref="AddRoundingModeRte"/>.
    /// Apply it at load time, and only on a device that reports
    /// shaderDenormPreserveFloat32 (RULES.md §2).
    /// </summary>
    public static byte[] AddDenormPreserve(byte[] spirv) => AddFloatMode(spirv, CapDenormPreserve, ModeDenormPreserve);

    /// <summary>
    /// The float controls RULES.md §2 asks for, for one device: RoundingModeRTE 32
    /// always, and DenormPreserve 32 where the device reports
    /// shaderDenormPreserveFloat32. Apply it to every module before
    /// <see cref="Vulkan.GpuDevice.LoadModule"/> (DeviceProbe does it for the probe).
    /// </summary>
    public static byte[] ForDevice(byte[] spirv, Vulkan.DeviceInfo device)
    {
        var s = AddRoundingModeRte(spirv);
        return device.DenormPreserveF32 ? AddDenormPreserve(s) : s;
    }

    static byte[] AddFloatMode(byte[] spirv, uint capability, uint executionMode)
    {
        var w = new uint[spirv.Length / 4];
        Buffer.BlockCopy(spirv, 0, w, 0, w.Length * 4);
        if (w.Length < 5 || w[0] != 0x07230203) throw new InvalidDataException("not SPIR-V");
        int lastCap = 0, lastExt = 0, lastMode = 0;
        bool hasCap = false, hasExt = false;
        var entries = new List<uint>();
        var done = new HashSet<uint>();
        for (int i = 5; i < w.Length;)
        {
            uint op = w[i] & 0xFFFF, n = w[i] >> 16;
            if (n == 0 || i + n > w.Length) throw new InvalidDataException("malformed SPIR-V");
            switch (op)
            {
                case OpCapability: lastCap = i + (int)n; hasCap |= w[i + 1] == capability; break;
                case OpExtension: lastExt = i + (int)n; hasExt |= Str(w, i + 1, (int)n - 1) == "SPV_KHR_float_controls"; break;
                case OpEntryPoint: entries.Add(w[i + 2]); lastMode = i + (int)n; break;
                case OpExecutionMode:
                    lastMode = i + (int)n;
                    if (n >= 4 && w[i + 2] == executionMode && w[i + 3] == 32) done.Add(w[i + 1]);
                    break;
                case OpExecutionModeId: lastMode = i + (int)n; break;
            }
            i += (int)n;
        }
        if (entries.Count == 0) throw new InvalidDataException("no entry point");
        var todo = entries.Where(e => !done.Contains(e)).ToList();
        if (todo.Count == 0) return spirv;
        bool needExt = !hasExt && w[1] < 0x00010400;
        int extAt = lastExt != 0 ? lastExt : lastCap;
        var o = new List<uint>(w.Length + 8 + 4 * todo.Count);
        for (int i = 0; i < w.Length; i++)
        {
            if (i == lastCap && !hasCap) o.AddRange([(2u << 16) | OpCapability, capability]);
            if (i == extAt && needExt)
            {
                var name = new byte[24];
                System.Text.Encoding.ASCII.GetBytes("SPV_KHR_float_controls").CopyTo(name, 0);
                o.Add((7u << 16) | OpExtension);
                for (int k = 0; k < 6; k++) o.Add(BitConverter.ToUInt32(name, 4 * k));
            }
            if (i == lastMode) foreach (var e in todo) o.AddRange([(4u << 16) | OpExecutionMode, e, executionMode, 32u]);
            o.Add(w[i]);
        }
        var b = new byte[o.Count * 4];
        Buffer.BlockCopy(o.ToArray(), 0, b, 0, b.Length);
        return b;
    }

    static string Str(uint[] w, int start, int words)
    {
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < words; k++)
            for (int b = 0; b < 4; b++)
            {
                char c = (char)((w[start + k] >> (8 * b)) & 0xFF);
                if (c == '\0') return sb.ToString();
                sb.Append(c);
            }
        return sb.ToString();
    }
}
