using System.IO.Compression;
using System.Text;

namespace BitExactCheck;

/// <summary>
/// Where the sediment goes: the same erosion run with and without deposition
/// (CPU mirror, bit-identical to the GPU), the difference of the final heights
/// as statistics and as a grayscale PNG (mid-gray = no difference, brighter =
/// higher with deposition).
/// </summary>
public static class SedimentMap
{
    public static string Run(int log2W, int steps, float g, int rounds, string? png)
    {
        int w = 1 << log2W, n = w * w;
        Erosion.SedRounds = 0;
        var plain = Erosion.Cpu(log2W, steps);
        Erosion.G = g; Erosion.SedRounds = rounds;
        var sed = Erosion.Cpu(log2W, steps);
        var h0 = Depressions.HeightsCpu(log2W, 0xF10Au, 8);
        double up = 0, down = 0, maxUp = 0;
        int higher = 0, lower = 0;
        var diff = new double[n];
        for (int i = 0; i < n; i++)
        {
            double d = BitConverter.UInt32BitsToSingle(sed.Heights[i]) - (double)BitConverter.UInt32BitsToSingle(plain.Heights[i]);
            diff[i] = d;
            if (d > 0) { higher++; up += d; maxUp = Math.Max(maxUp, d); }
            else if (d < 0) { lower++; down -= d; }
        }
        // Where is the deposit: by slope class of the initial map (steepest drop to a neighbour).
        double[] bins = [0.0005, 0.002, 0.008, double.MaxValue];
        var vol = new double[bins.Length];
        var cnt = new int[bins.Length];
        var tot = new int[bins.Length];
        for (int i = 0; i < n; i++)
        {
            int x = i & (w - 1), y = i >> log2W;
            double s = 0;
            for (int k = 0; k < 8; k++)
            {
                int nx = x + (k < 3 ? k - 1 : k < 5 ? (k == 3 ? -1 : 1) : k - 6), ny = y + (k < 3 ? -1 : k < 5 ? 0 : 1);
                if (nx < 0 || ny < 0 || nx >= w || ny >= w) continue;
                s = Math.Max(s, h0[i] - h0[ny * w + nx]);
            }
            int b = 0;
            while (s > bins[b]) b++;
            tot[b]++;
            if (diff[i] > 0) { vol[b] += diff[i]; cnt[b]++; }
        }
        var sb = new StringBuilder();
        sb.AppendLine($"{1 << log2W}² × {steps} steps, G = {g}, {rounds} Jacobi rounds per step, against the same run without deposition:");
        sb.AppendLine();
        sb.AppendLine($"- cells higher with deposition: {higher} ({100.0 * higher / n:F1}%), total {up:E3}, largest {maxUp:E3}");
        sb.AppendLine($"- cells lower with deposition: {lower} ({100.0 * lower / n:F1}%), total {down:E3} (more erosion downstream of the deposits, where the bed is steeper)");
        sb.AppendLine();
        sb.AppendLine("| steepest drop of the initial map | cells | raised | mean raise per cell of the class |");
        sb.AppendLine("|---|---|---|---|");
        string[] names = ["< 0.0005 (flats, valley floors)", "0.0005 – 0.002", "0.002 – 0.008", "> 0.008 (slopes)"];
        for (int b = 0; b < bins.Length; b++) sb.AppendLine($"| {names[b]} | {tot[b]} | {cnt[b]} | {vol[b] / Math.Max(tot[b], 1):E2} |");
        if (png != null)
        {
            double scale = 127.0 / Math.Max(maxUp, 1e-12);
            var px = new byte[n];
            for (int i = 0; i < n; i++) px[i] = (byte)Math.Clamp(128 + Math.Sign(diff[i]) * Math.Sqrt(Math.Abs(diff[i]) / Math.Max(maxUp, 1e-12)) * 127, 0, 255);   // square-root scale
            WritePng(png, w, w, px);
            sb.AppendLine();
            sb.AppendLine($"Map: `{Path.GetFileName(png)}` (square-root scale: mid-gray = no difference, white = most deposition, {maxUp:E2}).");
        }
        return sb.ToString();
    }

    static void WritePng(string path, int width, int height, byte[] gray)
    {
        using var f = File.Create(path);
        f.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            f.Write(len);
            var td = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            f.Write(td);
            var crc = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc(td));
            f.Write(crc);
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; ihdr[9] = 0;                               // 8-bit grayscale
        Chunk("IHDR", ihdr);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < height; y++) { z.WriteByte(0); z.Write(gray, y * width, width); }
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
    }

    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in d)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }
}
