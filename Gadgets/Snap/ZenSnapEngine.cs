using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZenGadgets.Gadgets.Snap;

public sealed class SnapOptions
{
    public string Format { get; set; } = "jpg"; // jpg | png | bmp
    public int JpegQuality { get; set; } = 85;  // 50..100
    public int MaxEdge { get; set; } = 1920;    // 0 = original size
    public bool StripMetadata { get; set; } = true;
    public string? OutputDirectory { get; set; }
    public string Suffix { get; set; } = "_snap";
}

public sealed class SnapResultItem
{
    public string SourcePath { get; init; } = "";
    public string OutputPath { get; init; } = "";
    public long OriginalBytes { get; init; }
    public long OutputBytes { get; init; }
    public int OriginalWidth { get; init; }
    public int OriginalHeight { get; init; }
    public int OutputWidth { get; init; }
    public int OutputHeight { get; init; }
    public bool Success { get; init; }
    public string? Error { get; init; }
}

public sealed class SnapBatchResult
{
    public int TotalCount => Items.Count;
    public int SucceededCount => Items.Count(i => i.Success);
    public int FailedCount => Items.Count(i => !i.Success);
    public long TotalOriginalBytes => Items.Where(i => i.Success).Sum(i => i.OriginalBytes);
    public long TotalOutputBytes => Items.Where(i => i.Success).Sum(i => i.OutputBytes);
    public long SavedBytes => Math.Max(0, TotalOriginalBytes - TotalOutputBytes);
    public List<SnapResultItem> Items { get; init; } = new();
}

public static class ZenSnapEngine
{
    private static readonly HashSet<string> SupportedExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".webp"
    };

    public static bool IsSupportedImage(string path) =>
        !string.IsNullOrWhiteSpace(path) && SupportedExts.Contains(Path.GetExtension(path));

    public static (int width, int height) ProbeDimensions(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count > 0)
            {
                var f = decoder.Frames[0];
                return (f.PixelWidth, f.PixelHeight);
            }
        }
        catch { }
        return (0, 0);
    }

    public static SnapBatchResult ConvertBatch(IEnumerable<string> inputPaths, SnapOptions options)
    {
        var results = new List<SnapResultItem>();
        foreach (var path in inputPaths)
        {
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path).Where(IsSupportedImage))
                {
                    results.Add(ConvertSingle(file, options));
                }
            }
            else if (File.Exists(path))
            {
                results.Add(ConvertSingle(path, options));
            }
            else
            {
                results.Add(new SnapResultItem
                {
                    SourcePath = path,
                    Success = false,
                    Error = "ファイルが見つかりません"
                });
            }
        }
        return new SnapBatchResult { Items = results };
    }

    public static SnapResultItem ConvertSingle(string sourcePath, SnapOptions options)
    {
        long origBytes = 0;
        try
        {
            origBytes = new FileInfo(sourcePath).Length;
            BitmapFrame frame;
            int exifOrientation = 1;

            using (var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                frame = decoder.Frames[0];
                exifOrientation = ReadExifOrientation(frame);
            }

            BitmapSource working = ApplyOrientation(frame, exifOrientation);
            int origW = working.PixelWidth;
            int origH = working.PixelHeight;

            // Resize if MaxEdge > 0 and larger than MaxEdge (never upscale)
            if (options.MaxEdge > 0 && Math.Max(origW, origH) > options.MaxEdge)
            {
                double scale = (double)options.MaxEdge / Math.Max(origW, origH);
                var scaled = new TransformedBitmap(working, new ScaleTransform(scale, scale));
                scaled.Freeze();
                working = scaled;
            }

            string fmt = (options.Format ?? "jpg").Trim().ToLowerInvariant();
            if (fmt == "jpeg") fmt = "jpg";
            if (fmt != "jpg" && fmt != "png" && fmt != "bmp") fmt = "jpg";

            string outDir = string.IsNullOrWhiteSpace(options.OutputDirectory)
                ? Path.Combine(Path.GetDirectoryName(sourcePath) ?? ".", "_ZenSnap")
                : options.OutputDirectory!;
            Directory.CreateDirectory(outDir);

            string stem = Path.GetFileNameWithoutExtension(sourcePath);
            string suffix = options.Suffix ?? "";
            string outPath = Path.Combine(outDir, $"{stem}{suffix}.{fmt}");
            if (string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
            {
                outPath = Path.Combine(outDir, $"{stem}_snap.{fmt}");
            }

            // Re-wrap pixels into a fresh BitmapFrame with zero BitmapMetadata -> 100% EXIF/GPS stripped!
            BitmapFrame outFrame = options.StripMetadata
                ? BitmapFrame.Create(working)
                : BitmapFrame.Create(working, null, frame.Metadata as BitmapMetadata, null);

            BitmapEncoder encoder = fmt switch
            {
                "png" => new PngBitmapEncoder(),
                "bmp" => new BmpBitmapEncoder(),
                _ => new JpegBitmapEncoder { QualityLevel = Math.Clamp(options.JpegQuality, 30, 100) }
            };
            encoder.Frames.Add(outFrame);

            using (var outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoder.Save(outFs);
            }

            long outBytes = new FileInfo(outPath).Length;
            return new SnapResultItem
            {
                SourcePath = sourcePath,
                OutputPath = outPath,
                OriginalBytes = origBytes,
                OutputBytes = outBytes,
                OriginalWidth = origW,
                OriginalHeight = origH,
                OutputWidth = working.PixelWidth,
                OutputHeight = working.PixelHeight,
                Success = true
            };
        }
        catch (Exception ex)
        {
            return new SnapResultItem
            {
                SourcePath = sourcePath,
                OriginalBytes = origBytes,
                Success = false,
                Error = ex.Message
            };
        }
    }

    private static int ReadExifOrientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("System.Photo.Orientation"))
            {
                object? val = meta.GetQuery("System.Photo.Orientation");
                if (val is ushort u) return u;
            }
        }
        catch { }
        return 1;
    }

    private static BitmapSource ApplyOrientation(BitmapSource src, int orientation)
    {
        double angle = orientation switch
        {
            3 => 180,
            6 => 90,
            8 => 270,
            _ => 0
        };
        if (angle == 0) return src;
        var rotated = new TransformedBitmap(src, new RotateTransform(angle));
        rotated.Freeze();
        return rotated;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024.0):0.00} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }
}
