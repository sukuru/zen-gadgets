using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZenGadgets.Gadgets.Qr;

public sealed class QrMatrixResult
{
    public bool Success { get; init; }
    public int Version { get; init; }
    public int Size { get; init; }
    public int PayloadBytes { get; init; }
    public bool[,] Modules { get; init; } = new bool[0, 0];
    public string? Error { get; init; }
}

/// <summary>
/// Pure C# ISO/IEC 18004 QR Code encoder (Byte mode UTF-8, Versions 1-10, Error Correction Level M, 8-mask optimal selection).
/// Zero external libraries.
/// </summary>
public static class ZenQrEngine
{
    // ISO/IEC 18004 Level M tables for Versions 1..10:
    // (DataCodewords, EcPerBlock, Group1Blocks, Group1DataCw, Group2Blocks, Group2DataCw)
    private static readonly (int TotalData, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)[] SpecM =
    {
        default,
        (16,  10, 1, 16, 0,  0), // V1  (21x21)
        (28,  16, 1, 28, 0,  0), // V2  (25x25)
        (44,  26, 1, 44, 0,  0), // V3  (29x29)
        (64,  18, 2, 32, 0,  0), // V4  (33x33)
        (86,  24, 2, 43, 0,  0), // V5  (37x37)
        (108, 16, 4, 27, 0,  0), // V6  (41x41)
        (124, 18, 4, 31, 0,  0), // V7  (45x45)
        (154, 22, 2, 38, 2, 39), // V8  (49x49)
        (182, 22, 3, 36, 2, 37), // V9  (53x53)
        (216, 26, 4, 43, 1, 44), // V10 (57x57)
    };

    private static readonly int[][] AlignCoords =
    {
        Array.Empty<int>(),
        Array.Empty<int>(),
        new[] { 6, 18 },
        new[] { 6, 22 },
        new[] { 6, 26 },
        new[] { 6, 30 },
        new[] { 6, 34 },
        new[] { 6, 22, 38 },
        new[] { 6, 24, 42 },
        new[] { 6, 26, 46 },
        new[] { 6, 28, 50 },
    };

    // Precomputed 18-bit Golay(18,6) Version Info strings for V7..V10
    private static readonly int[] VersionBits =
    {
        0, 0, 0, 0, 0, 0, 0,
        0x07C94, // V7
        0x085BC, // V8
        0x09A99, // V9
        0x0A4D3, // V10
    };

    // Precomputed 15-bit BCH Format Info strings for EC Level M (00) + Mask 0..7 (already XOR'd with 0x5412)
    private static readonly int[] FormatBitsM =
    {
        0x5412, 0x5125, 0x5E7C, 0x5B4B, 0x45F9, 0x40CE, 0x4F97, 0x4AA0
    };

    public static string BuildWifiPayload(string ssid, string password, string auth = "WPA", bool hidden = false)
    {
        static string Esc(string s) => (s ?? "")
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace(":", "\\:");
        string a = string.IsNullOrWhiteSpace(auth) ? "WPA" : auth.Trim().ToUpperInvariant();
        string p = a == "NOPASS" ? "" : Esc(password);
        return $"WIFI:T:{a};S:{Esc(ssid)};P:{p};{(hidden ? "H:true;" : "")};";
    }

    public static QrMatrixResult Encode(string text)
    {
        if (string.IsNullOrEmpty(text))
            return new QrMatrixResult { Success = false, Error = "QR コードにするテキストを入力してください。" };

        byte[] payload = Encoding.UTF8.GetBytes(text);

        // Pick smallest version 1..10 that fits Byte mode header (4-bit mode + 8/16-bit length) + payload
        int version = -1;
        for (int v = 1; v <= 10; v++)
        {
            int countBits = v <= 9 ? 8 : 16;
            int neededBytes = (4 + countBits + payload.Length * 8 + 7) / 8;
            if (neededBytes <= SpecM[v].TotalData)
            {
                version = v;
                break;
            }
        }
        if (version < 0)
            return new QrMatrixResult { Success = false, Error = $"テキストが長すぎます（最大 213 バイト / 現在 {payload.Length} バイト）。" };

        var spec = SpecM[version];
        byte[] dataCw = BuildDataCodewords(payload, version, spec.TotalData);
        byte[] finalStream = BuildInterleavedCodewords(dataCw, spec);

        int size = 17 + version * 4;
        var baseModules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFunctionPatterns(baseModules, isFunction, version, size);
        PlaceDataBits(baseModules, isFunction, size, finalStream);

        // Evaluate all 8 mask patterns and choose lowest penalty
        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        bool[,] bestMatrix = baseModules;

        for (int mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])baseModules.Clone();
            ApplyMask(candidate, isFunction, size, mask);
            DrawFormatInfo(candidate, size, FormatBitsM[mask]);
            if (version >= 7) DrawVersionInfo(candidate, size, VersionBits[version]);

            int pen = ComputePenalty(candidate, size);
            if (pen < bestPenalty)
            {
                bestPenalty = pen;
                bestMask = mask;
                bestMatrix = candidate;
            }
        }

        return new QrMatrixResult
        {
            Success = true,
            Version = version,
            Size = size,
            PayloadBytes = payload.Length,
            Modules = bestMatrix
        };
    }

    public static BitmapSource RenderBitmap(QrMatrixResult qr, int pixelsPerModule = 8, int quietModules = 4)
    {
        int totalMod = qr.Size + quietModules * 2;
        int imgPx = totalMod * pixelsPerModule;
        int stride = imgPx * 4;
        byte[] pixels = new byte[stride * imgPx];

        // Fill white background
        Array.Fill(pixels, (byte)255);

        for (int y = 0; y < qr.Size; y++)
        {
            for (int x = 0; x < qr.Size; x++)
            {
                if (!qr.Modules[y, x]) continue;
                int px0 = (x + quietModules) * pixelsPerModule;
                int py0 = (y + quietModules) * pixelsPerModule;
                for (int dy = 0; dy < pixelsPerModule; dy++)
                {
                    int rowOff = (py0 + dy) * stride + px0 * 4;
                    for (int dx = 0; dx < pixelsPerModule; dx++)
                    {
                        int idx = rowOff + dx * 4;
                        pixels[idx] = 15;     // B
                        pixels[idx + 1] = 23; // G
                        pixels[idx + 2] = 42; // R (#0F172A deep ink)
                        pixels[idx + 3] = 255;
                    }
                }
            }
        }

        var bmp = BitmapSource.Create(imgPx, imgPx, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    public static void SavePng(QrMatrixResult qr, string outPath, int pixelsPerModule = 10)
    {
        var bmp = RenderBitmap(qr, pixelsPerModule, quietModules: 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None);
        enc.Save(fs);
    }

    private static byte[] BuildDataCodewords(byte[] payload, int version, int totalDataCw)
    {
        var bits = new List<bool>(totalDataCw * 8);
        static void PushBits(List<bool> b, int val, int count)
        {
            for (int i = count - 1; i >= 0; i--) b.Add(((val >> i) & 1) != 0);
        }

        PushBits(bits, 0b0100, 4); // Byte mode
        PushBits(bits, payload.Length, version <= 9 ? 8 : 16);
        foreach (byte by in payload) PushBits(bits, by, 8);

        int capacityBits = totalDataCw * 8;
        int term = Math.Min(4, capacityBits - bits.Count);
        for (int i = 0; i < term; i++) bits.Add(false);
        while (bits.Count % 8 != 0) bits.Add(false);

        var bytes = new byte[totalDataCw];
        int cwIdx = 0;
        for (int i = 0; i < bits.Count; i += 8)
        {
            byte val = 0;
            for (int j = 0; j < 8; j++)
                if (bits[i + j]) val |= (byte)(1 << (7 - j));
            bytes[cwIdx++] = val;
        }

        byte[] pad = { 0xEC, 0x11 };
        int p = 0;
        while (cwIdx < totalDataCw) bytes[cwIdx++] = pad[p++ & 1];
        return bytes;
    }

    private static byte[] BuildInterleavedCodewords(
        byte[] dataCw,
        (int TotalData, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data) spec)
    {
        var dataBlocks = new List<byte[]>();
        var ecBlocks = new List<byte[]>();
        byte[] rsDiv = RsComputeDivisor(spec.EcPerBlock);

        int offset = 0;
        for (int i = 0; i < spec.G1Blocks; i++)
        {
            var blk = new byte[spec.G1Data];
            Buffer.BlockCopy(dataCw, offset, blk, 0, spec.G1Data);
            offset += spec.G1Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(RsComputeRemainder(blk, rsDiv));
        }
        for (int i = 0; i < spec.G2Blocks; i++)
        {
            var blk = new byte[spec.G2Data];
            Buffer.BlockCopy(dataCw, offset, blk, 0, spec.G2Data);
            offset += spec.G2Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(RsComputeRemainder(blk, rsDiv));
        }

        var result = new List<byte>(spec.TotalData + (spec.G1Blocks + spec.G2Blocks) * spec.EcPerBlock);
        int maxDataLen = Math.Max(spec.G1Data, spec.G2Data);
        for (int i = 0; i < maxDataLen; i++)
        {
            foreach (var blk in dataBlocks)
                if (i < blk.Length) result.Add(blk[i]);
        }
        for (int i = 0; i < spec.EcPerBlock; i++)
        {
            foreach (var ec in ecBlocks) result.Add(ec[i]);
        }
        return result.ToArray();
    }

    private static byte[] RsComputeDivisor(int degree)
    {
        byte[] res = new byte[degree];
        res[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                res[j] = GfMul(res[j], root);
                if (j + 1 < degree) res[j] ^= res[j + 1];
            }
            root = GfMul(root, 0x02);
        }
        return res;
    }

    private static byte[] RsComputeRemainder(byte[] data, byte[] divisor)
    {
        byte[] rem = new byte[divisor.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Buffer.BlockCopy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (int i = 0; i < rem.Length; i++)
                rem[i] ^= GfMul(divisor[i], factor);
        }
        return rem;
    }

    private static byte GfMul(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version, int size)
    {
        // Timing patterns
        for (int i = 0; i < size; i++)
        {
            SetFn(m, fn, 6, i, i % 2 == 0);
            SetFn(m, fn, i, 6, i % 2 == 0);
        }

        // Finder patterns + separators
        DrawFinder(m, fn, size, 3, 3);
        DrawFinder(m, fn, size, size - 4, 3);
        DrawFinder(m, fn, size, 3, size - 4);

        // Alignment patterns
        int[] coords = AlignCoords[version];
        for (int i = 0; i < coords.Length; i++)
        {
            for (int j = 0; j < coords.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == coords.Length - 1) || (i == coords.Length - 1 && j == 0))
                    continue;
                DrawAlignment(m, fn, coords[i], coords[j]);
            }
        }

        // Reserve format info areas & dark module
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6) { fn[8, i] = true; fn[i, 8] = true; }
        }
        for (int i = 0; i < 8; i++) fn[8, size - 1 - i] = true;
        for (int i = 0; i < 7; i++) fn[size - 1 - i, 8] = true;
        SetFn(m, fn, 8, size - 8, true); // Dark module

        // Reserve version info areas (V7+)
        if (version >= 7)
        {
            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    fn[i, size - 11 + j] = true;
                    fn[size - 11 + j, i] = true;
                }
            }
        }
    }

    private static void DrawFinder(bool[,] m, bool[,] fn, int size, int cx, int cy)
    {
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (x < 0 || x >= size || y < 0 || y >= size) continue;
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFn(m, fn, x, y, dist != 2 && dist != 4);
            }
        }
    }

    private static void DrawAlignment(bool[,] m, bool[,] fn, int cx, int cy)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
                SetFn(m, fn, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    private static void SetFn(bool[,] m, bool[,] fn, int x, int y, bool dark)
    {
        m[y, x] = dark;
        fn[y, x] = true;
    }

    private static void PlaceDataBits(bool[,] m, bool[,] fn, int size, byte[] data)
    {
        int bitIdx = 0;
        int totalBits = data.Length * 8;
        bool upward = true;

        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                int y = upward ? size - 1 - vert : vert;
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    if (fn[y, x]) continue;
                    bool dark = false;
                    if (bitIdx < totalBits)
                    {
                        dark = ((data[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }
                    m[y, x] = dark;
                }
            }
            upward = !upward;
        }
    }

    private static void ApplyMask(bool[,] m, bool[,] fn, int size, int mask)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (fn[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => (x * y) % 2 + (x * y) % 3 == 0,
                    6 => ((x * y) % 2 + (x * y) % 3) % 2 == 0,
                    _ => ((x + y) % 2 + (x * y) % 3) % 2 == 0
                };
                if (invert) m[y, x] = !m[y, x];
            }
        }
    }

    private static void DrawFormatInfo(bool[,] m, int size, int bits)
    {
        // Around top-left finder
        for (int i = 0; i <= 5; i++) m[8, i] = ((bits >> (14 - i)) & 1) != 0;
        m[8, 7] = ((bits >> 8) & 1) != 0;
        m[8, 8] = ((bits >> 7) & 1) != 0;
        m[7, 8] = ((bits >> 6) & 1) != 0;
        for (int i = 0; i <= 5; i++) m[5 - i, 8] = ((bits >> (5 - i)) & 1) != 0;

        // Top-right & bottom-left
        for (int i = 0; i < 8; i++) m[8, size - 1 - i] = ((bits >> i) & 1) != 0;
        for (int i = 0; i < 7; i++) m[size - 1 - i, 8] = ((bits >> (14 - i)) & 1) != 0;
    }

    private static void DrawVersionInfo(bool[,] m, int size, int bits)
    {
        for (int i = 0; i < 18; i++)
        {
            bool dark = ((bits >> i) & 1) != 0;
            int a = size - 11 + (i % 3);
            int b = i / 3;
            m[b, a] = dark;
            m[a, b] = dark;
        }
    }

    private static int ComputePenalty(bool[,] m, int size)
    {
        int penalty = 0;
        // Rule 1: 5+ consecutive same-color modules in row or col
        for (int y = 0; y < size; y++)
        {
            int run = 1;
            for (int x = 1; x < size; x++)
            {
                if (m[y, x] == m[y, x - 1]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }
        for (int x = 0; x < size; x++)
        {
            int run = 1;
            for (int y = 1; y < size; y++)
            {
                if (m[y, x] == m[y - 1, x]) run++;
                else { if (run >= 5) penalty += 3 + (run - 5); run = 1; }
            }
            if (run >= 5) penalty += 3 + (run - 5);
        }

        // Rule 2: 2x2 blocks
        for (int y = 0; y < size - 1; y++)
            for (int x = 0; x < size - 1; x++)
                if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1])
                    penalty += 3;

        // Rule 4: dark ratio balance
        int dark = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (m[y, x]) dark++;
        int k = Math.Abs(dark * 20 - size * size * 10) / (size * size);
        penalty += k * 10;

        return penalty;
    }
}
