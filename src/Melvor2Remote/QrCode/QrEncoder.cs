using System.Text;

namespace Melvor2Remote.QrCode;

/// <summary>
/// Clean-room ISO/IEC 18004 Byte-mode QR code encoder (Error Correction Level M, Versions 1-6).
/// Covers pairing URLs up to 106 UTF-8 bytes without external dependencies.
/// </summary>
public static class QrEncoder
{
    private readonly record struct VersionSpec(
        int Version,
        int DataCodewords,
        int EcCodewordsPerBlock,
        int NumBlocksGroup1,
        int DataCodewordsGroup1,
        int NumBlocksGroup2,
        int DataCodewordsGroup2,
        int[] AlignmentCenters);

    // ISO/IEC 18004 EC Level M tables for Versions 1..6.
    private static readonly VersionSpec[] Specs =
    {
        new(1, 16, 10, 1, 16, 0, 0, Array.Empty<int>()),
        new(2, 28, 16, 1, 28, 0, 0, new[] { 6, 18 }),
        new(3, 44, 26, 1, 44, 0, 0, new[] { 6, 22 }),
        new(4, 64, 18, 2, 32, 0, 0, new[] { 6, 26 }),
        new(5, 86, 24, 2, 43, 0, 0, new[] { 6, 30 }),
        new(6, 108, 16, 4, 27, 0, 0, new[] { 6, 34 }),
    };

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static QrEncoder()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++)
            GfExp[i] = GfExp[i - 255];
    }

    public static bool[,] Encode(string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        VersionSpec spec = ChooseSpec(utf8.Length);
        int size = 17 + spec.Version * 4;

        byte[] dataCodewords = BuildDataCodewords(utf8, spec);
        byte[] finalCodewords = BuildInterleavedCodewords(dataCodewords, spec);

        bool[,] modules = new bool[size, size];
        bool[,] isFunction = new bool[size, size];

        PlaceFinder(modules, isFunction, 0, 0);
        PlaceFinder(modules, isFunction, size - 7, 0);
        PlaceFinder(modules, isFunction, 0, size - 7);
        PlaceSeparators(isFunction, size);
        PlaceTiming(modules, isFunction, size);
        PlaceAlignmentPatterns(modules, isFunction, spec.AlignmentCenters);
        ReserveFormatInfo(isFunction, size);
        // Dark module at (4*V + 9, 8) -> row = size - 8, col = 8
        SetFunction(modules, isFunction, size - 8, 8, true);

        PlaceCodewords(modules, isFunction, finalCodewords, size);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,] bestMatrix = modules;

        for (int mask = 0; mask < 8; mask++)
        {
            bool[,] candidate = (bool[,])modules.Clone();
            ApplyMask(candidate, isFunction, mask, size);
            WriteFormatInfo(candidate, mask, size); // EC level M = 00
            int penalty = ComputePenalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        _ = bestMask;
        return bestMatrix;
    }

    public static string ToSvg(bool[,] matrix, int quietZone = 4, int modulePx = 6, string dark = "#111318", string light = "#ffffff")
    {
        int size = matrix.GetLength(0);
        int total = (size + quietZone * 2) * modulePx;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {total} {total}\" width=\"{total}\" height=\"{total}\" shape-rendering=\"crispEdges\">");
        sb.Append($"<rect width=\"{total}\" height=\"{total}\" fill=\"{light}\"/>");
        sb.Append($"<path fill=\"{dark}\" d=\"");
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (!matrix[r, c]) continue;
                int x = (c + quietZone) * modulePx;
                int y = (r + quietZone) * modulePx;
                sb.Append($"M{x},{y}h{modulePx}v{modulePx}h-{modulePx}z");
            }
        }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    private static VersionSpec ChooseSpec(int byteLen)
    {
        // Byte mode overhead: 4 bits mode + 8 bits length (versions 1..9) + up to 4 bits terminator = 12 bits + payload.
        foreach (var spec in Specs)
        {
            int maxBytes = spec.DataCodewords - 2;
            if (byteLen <= maxBytes) return spec;
        }
        throw new ArgumentException($"QR payload too long ({byteLen} bytes; max supported is {Specs[^1].DataCodewords - 2}).");
    }

    private static byte[] BuildDataCodewords(byte[] payload, VersionSpec spec)
    {
        var bits = new List<bool>(spec.DataCodewords * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode indicator
        AppendBits(bits, payload.Length, 8); // Length for versions 1..9
        foreach (byte b in payload) AppendBits(bits, b, 8);

        int capacityBits = spec.DataCodewords * 8;
        int terminator = Math.Min(4, capacityBits - bits.Count);
        for (int i = 0; i < terminator; i++) bits.Add(false);
        while (bits.Count % 8 != 0) bits.Add(false);

        byte[] result = new byte[spec.DataCodewords];
        int byteCount = bits.Count / 8;
        for (int i = 0; i < byteCount; i++)
        {
            int v = 0;
            for (int b = 0; b < 8; b++)
                v = (v << 1) | (bits[i * 8 + b] ? 1 : 0);
            result[i] = (byte)v;
        }

        byte[] pads = { 0xEC, 0x11 };
        for (int i = byteCount, p = 0; i < result.Length; i++, p ^= 1)
            result[i] = pads[p];

        return result;
    }

    private static void AppendBits(List<bool> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
            bits.Add(((value >> i) & 1) != 0);
    }

    private static byte[] BuildInterleavedCodewords(byte[] data, VersionSpec spec)
    {
        var dataBlocks = new List<byte[]>();
        var ecBlocks = new List<byte[]>();
        byte[] generator = BuildRsGenerator(spec.EcCodewordsPerBlock);

        int offset = 0;
        for (int i = 0; i < spec.NumBlocksGroup1; i++)
        {
            byte[] block = new byte[spec.DataCodewordsGroup1];
            Array.Copy(data, offset, block, 0, block.Length);
            offset += block.Length;
            dataBlocks.Add(block);
            ecBlocks.Add(ComputeRsRemainder(block, generator, spec.EcCodewordsPerBlock));
        }
        for (int i = 0; i < spec.NumBlocksGroup2; i++)
        {
            byte[] block = new byte[spec.DataCodewordsGroup2];
            Array.Copy(data, offset, block, 0, block.Length);
            offset += block.Length;
            dataBlocks.Add(block);
            ecBlocks.Add(ComputeRsRemainder(block, generator, spec.EcCodewordsPerBlock));
        }

        var output = new List<byte>(data.Length + ecBlocks.Count * spec.EcCodewordsPerBlock);
        int maxDataLen = dataBlocks.Max(b => b.Length);
        for (int i = 0; i < maxDataLen; i++)
            foreach (var b in dataBlocks)
                if (i < b.Length) output.Add(b[i]);

        for (int i = 0; i < spec.EcCodewordsPerBlock; i++)
            foreach (var b in ecBlocks)
                output.Add(b[i]);

        return output.ToArray();
    }

    private static byte GfMul(byte a, byte b) =>
        (a == 0 || b == 0) ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static byte[] BuildRsGenerator(int degree)
    {
        byte[] poly = { 1 };
        for (int i = 0; i < degree; i++)
        {
            byte root = GfExp[i];
            byte[] next = new byte[poly.Length + 1];
            for (int j = 0; j < poly.Length; j++)
            {
                next[j] ^= poly[j];
                next[j + 1] ^= GfMul(poly[j], root);
            }
            poly = next;
        }
        return poly;
    }

    private static byte[] ComputeRsRemainder(byte[] data, byte[] generator, int ecLen)
    {
        byte[] rem = new byte[ecLen];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecLen - 1);
            rem[ecLen - 1] = 0;
            for (int j = 0; j < ecLen; j++)
                rem[j] ^= GfMul(generator[j + 1], factor);
        }
        return rem;
    }

    private static void SetFunction(bool[,] modules, bool[,] isFunction, int r, int c, bool val)
    {
        modules[r, c] = val;
        isFunction[r, c] = true;
    }

    private static void PlaceFinder(bool[,] modules, bool[,] isFunction, int top, int left)
    {
        for (int r = 0; r < 7; r++)
        {
            for (int c = 0; c < 7; c++)
            {
                bool outer = r is 0 or 6 || c is 0 or 6;
                bool inner = r is >= 2 and <= 4 && c is >= 2 and <= 4;
                SetFunction(modules, isFunction, top + r, left + c, outer || inner);
            }
        }
    }

    private static void PlaceSeparators(bool[,] isFunction, int size)
    {
        for (int i = 0; i < 8; i++)
        {
            isFunction[7, i] = true;
            isFunction[i, 7] = true;
            isFunction[7, size - 1 - i] = true;
            isFunction[i, size - 8] = true;
            isFunction[size - 8, i] = true;
            isFunction[size - 1 - i, 7] = true;
        }
    }

    private static void PlaceTiming(bool[,] modules, bool[,] isFunction, int size)
    {
        for (int i = 8; i < size - 8; i++)
        {
            bool dark = (i % 2) == 0;
            if (!isFunction[6, i]) SetFunction(modules, isFunction, 6, i, dark);
            if (!isFunction[i, 6]) SetFunction(modules, isFunction, i, 6, dark);
        }
    }

    private static void PlaceAlignmentPatterns(bool[,] modules, bool[,] isFunction, int[] centers)
    {
        if (centers.Length == 0) return;
        foreach (int cr in centers)
        {
            foreach (int cc in centers)
            {
                if (isFunction[cr, cc]) continue;
                for (int dr = -2; dr <= 2; dr++)
                {
                    for (int dc = -2; dc <= 2; dc++)
                    {
                        bool dark = Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1;
                        SetFunction(modules, isFunction, cr + dr, cc + dc, dark);
                    }
                }
            }
        }
    }

    private static void ReserveFormatInfo(bool[,] isFunction, int size)
    {
        for (int i = 0; i < 9; i++)
        {
            isFunction[8, i] = true;
            isFunction[i, 8] = true;
        }
        for (int i = 0; i < 8; i++)
        {
            isFunction[8, size - 1 - i] = true;
            isFunction[size - 1 - i, 8] = true;
        }
    }

    private static void PlaceCodewords(bool[,] modules, bool[,] isFunction, byte[] codewords, int size)
    {
        int bitIdx = 0;
        int totalBits = codewords.Length * 8;
        int col = size - 1;
        bool goingUp = true;

        while (col > 0)
        {
            if (col == 6) col--; // skip timing column
            for (int step = 0; step < size; step++)
            {
                int row = goingUp ? (size - 1 - step) : step;
                for (int dc = 0; dc < 2; dc++)
                {
                    int c = col - dc;
                    if (isFunction[row, c]) continue;
                    bool dark = false;
                    if (bitIdx < totalBits)
                    {
                        dark = ((codewords[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }
                    modules[row, c] = dark;
                }
            }
            col -= 2;
            goingUp = !goingUp;
        }
    }

    private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask, int size)
    {
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (isFunction[r, c]) continue;
                bool invert = mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => ((r / 2) + (c / 3)) % 2 == 0,
                    5 => ((r * c) % 2) + ((r * c) % 3) == 0,
                    6 => (((r * c) % 2) + ((r * c) % 3)) % 2 == 0,
                    7 => (((r + c) % 2) + ((r * c) % 3)) % 2 == 0,
                    _ => false
                };
                if (invert) modules[r, c] = !modules[r, c];
            }
        }
    }

    private static void WriteFormatInfo(bool[,] modules, int mask, int size)
    {
        // EC Level M = 00
        int data = (0b00 << 3) | mask;
        int rem = data << 10;
        const int poly = 0x537;
        for (int i = 14; i >= 10; i--)
        {
            if (((rem >> i) & 1) != 0)
                rem ^= poly << (i - 10);
        }
        int bits = ((data << 10) | rem) ^ 0x5412;

        // First copy (top-left)
        for (int i = 0; i <= 5; i++) modules[8, i] = ((bits >> (14 - i)) & 1) != 0;
        modules[8, 7] = ((bits >> 8) & 1) != 0;
        modules[8, 8] = ((bits >> 7) & 1) != 0;
        modules[7, 8] = ((bits >> 6) & 1) != 0;
        for (int i = 9; i < 15; i++) modules[14 - i, 8] = ((bits >> (14 - i)) & 1) != 0;

        // Second copy (bottom-left and top-right)
        for (int i = 0; i <= 6; i++) modules[size - 1 - i, 8] = ((bits >> (14 - i)) & 1) != 0;
        for (int i = 7; i < 15; i++) modules[8, size - 15 + i] = ((bits >> (14 - i)) & 1) != 0;
    }

    private static int ComputePenalty(bool[,] m, int size)
    {
        int penalty = 0;
        for (int r = 0; r < size; r++)
        {
            int run = 1;
            for (int c = 1; c < size; c++)
            {
                if (m[r, c] == m[r, c - 1]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }
        for (int c = 0; c < size; c++)
        {
            int run = 1;
            for (int r = 1; r < size; r++)
            {
                if (m[r, c] == m[r - 1, c]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }
        for (int r = 0; r < size - 1; r++)
            for (int c = 0; c < size - 1; c++)
                if (m[r, c] == m[r + 1, c] && m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c + 1])
                    penalty += 3;

        int darkCount = 0;
        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++)
                if (m[r, c]) darkCount++;
        int pct = darkCount * 100 / (size * size);
        penalty += Math.Abs(pct - 50) / 5 * 10;
        return penalty;
    }
}
