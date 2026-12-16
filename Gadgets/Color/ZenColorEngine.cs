using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ZenGadgets.Gadgets.ColorPicker;

public sealed class ColorHistoryItem
{
    public string Hex { get; set; } = "#38BDF8";
    public byte R { get; set; } = 56;
    public byte G { get; set; } = 189;
    public byte B { get; set; } = 248;
    public DateTime PickedAt { get; set; } = DateTime.Now;
}

public sealed class ZenColorService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly object _lock = new();
    private List<ColorHistoryItem> _items = new();

    public static string StorePath
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZenGadgets");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "zencolor.json");
        }
    }

    public event Action? HistoryChanged;

    public ZenColorService()
    {
        Reload();
    }

    public void Reload()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(StorePath))
                {
                    var list = JsonSerializer.Deserialize<List<ColorHistoryItem>>(File.ReadAllText(StorePath));
                    if (list != null) { _items = list; return; }
                }
            }
            catch { }
            _items = new List<ColorHistoryItem>();
        }
    }

    public List<ColorHistoryItem> GetAll()
    {
        lock (_lock) return _items.ToList();
    }

    public ColorHistoryItem Record(byte r, byte g, byte b)
    {
        string hex = FormatHex(r, g, b);
        ColorHistoryItem item;
        lock (_lock)
        {
            _items.RemoveAll(x => x.Hex.Equals(hex, StringComparison.OrdinalIgnoreCase));
            item = new ColorHistoryItem { Hex = hex, R = r, G = g, B = b, PickedAt = DateTime.Now };
            _items.Insert(0, item);
            if (_items.Count > 40) _items.RemoveRange(40, _items.Count - 40);
            SaveUnlocked();
        }
        HistoryChanged?.Invoke();
        return item;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
            SaveUnlocked();
        }
        HistoryChanged?.Invoke();
    }

    private void SaveUnlocked()
    {
        try { File.WriteAllText(StorePath, JsonSerializer.Serialize(_items, JsonOpts)); } catch { }
    }

    public static string FormatHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";
    public static string FormatWpfHex(byte r, byte g, byte b) => $"#FF{r:X2}{g:X2}{b:X2}";
    public static string FormatRgb(byte r, byte g, byte b) => $"rgb({r}, {g}, {b})";

    public static (int H, int S, int L) RgbToHsl(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        double max = Math.Max(rf, Math.Max(gf, bf));
        double min = Math.Min(rf, Math.Min(gf, bf));
        double h = 0, s = 0, l = (max + min) / 2.0;

        if (Math.Abs(max - min) > 1e-6)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (max == rf) h = (gf - bf) / d + (gf < bf ? 6 : 0);
            else if (max == gf) h = (bf - rf) / d + 2;
            else h = (rf - gf) / d + 4;
            h /= 6.0;
        }
        return ((int)Math.Round(h * 360), (int)Math.Round(s * 100), (int)Math.Round(l * 100));
    }

    public static string FormatHsl(byte r, byte g, byte b)
    {
        var (h, s, l) = RgbToHsl(r, g, b);
        return $"hsl({h}, {s}%, {l}%)";
    }

    public static bool TryParseHex(string input, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        string s = input.Trim().TrimStart('#');
        if (s.Length == 8) s = s[2..];
        if (s.Length == 3) s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        if (s.Length != 6) return false;
        return byte.TryParse(s[0..2], System.Globalization.NumberStyles.HexNumber, null, out r)
            && byte.TryParse(s[2..4], System.Globalization.NumberStyles.HexNumber, null, out g)
            && byte.TryParse(s[4..6], System.Globalization.NumberStyles.HexNumber, null, out b);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    public static (int X, int Y) GetCursorScreenPos()
    {
        GetCursorPos(out var pt);
        return (pt.X, pt.Y);
    }

    public static (byte R, byte G, byte B, BitmapSource? Loupe) SampleAroundCursor(int radius = 5)
    {
        var (cx, cy) = GetCursorScreenPos();
        int size = radius * 2 + 1;
        try
        {
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(cx - radius, cy - radius, 0, 0, new System.Drawing.Size(size, size), CopyPixelOperation.SourceCopy);
            }
            var center = bmp.GetPixel(radius, radius);

            var rect = new Rectangle(0, 0, size, size);
            var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            BitmapSource src;
            try
            {
                src = BitmapSource.Create(
                    size, size, 96, 96,
                    System.Windows.Media.PixelFormats.Bgra32,
                    null,
                    data.Scan0,
                    data.Stride * size,
                    data.Stride);
                src.Freeze();
            }
            finally
            {
                bmp.UnlockBits(data);
            }

            return (center.R, center.G, center.B, src);
        }
        catch
        {
            return (0, 0, 0, null);
        }
    }
}
