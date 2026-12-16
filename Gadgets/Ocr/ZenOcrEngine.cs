using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ZenGadgets.Gadgets.Ocr;

public sealed class OcrResult
{
    public bool Success { get; init; }
    public string Language { get; init; } = "";
    public string Text { get; init; } = "";
    public string? Error { get; init; }
}

/// <summary>
/// Zero-dependency offline OCR powered by Windows 10/11 built-in Windows.Media.Ocr.OcrEngine.
/// </summary>
public static class ZenOcrEngine
{
    private static readonly Regex CjkSpaceRegex = new(
        @"(?<=[\u3000-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF])\s+(?=[\u3000-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF])",
        RegexOptions.Compiled);

    public static async Task<OcrResult> RecognizeScreenRectAsync(Rectangle physicalRect, string? langTag = null)
    {
        if (physicalRect.Width < 4 || physicalRect.Height < 4)
            return new OcrResult { Success = false, Error = "選択範囲が小さすぎます。" };

        string tmpPath = Path.Combine(Path.GetTempPath(), $"zenocr_{Guid.NewGuid():N}.png");
        try
        {
            using (var raw = new Bitmap(physicalRect.Width, physicalRect.Height, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(raw))
                {
                    g.CopyFromScreen(physicalRect.Left, physicalRect.Top, 0, 0, physicalRect.Size, CopyPixelOperation.SourceCopy);
                }

                // Upscale smaller captures 2x for significantly cleaner small-font Japanese/English OCR
                if (raw.Width < 1200 && raw.Height < 900)
                {
                    using var scaled = new Bitmap(raw.Width * 2, raw.Height * 2, PixelFormat.Format32bppArgb);
                    using (var sg = Graphics.FromImage(scaled))
                    {
                        sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        sg.DrawImage(raw, 0, 0, scaled.Width, scaled.Height);
                    }
                    scaled.Save(tmpPath, ImageFormat.Png);
                }
                else
                {
                    raw.Save(tmpPath, ImageFormat.Png);
                }
            }

            return await RecognizeImageFileAsync(tmpPath, langTag).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new OcrResult { Success = false, Error = ex.Message };
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
        }
    }

    public static async Task<OcrResult> RecognizeBitmapAsync(Bitmap bitmap, string? langTag = null)
    {
        string tmpPath = Path.Combine(Path.GetTempPath(), $"zenocr_{Guid.NewGuid():N}.png");
        try
        {
            bitmap.Save(tmpPath, ImageFormat.Png);
            return await RecognizeImageFileAsync(tmpPath, langTag).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new OcrResult { Success = false, Error = ex.Message };
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
        }
    }

    public static async Task<OcrResult> RecognizeImageFileAsync(string imagePath, string? langTag = null)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return new OcrResult { Success = false, Error = "画像ファイルが見つかりません。" };

        string fullPath = Path.GetFullPath(imagePath);
        string escapedPath = fullPath.Replace("'", "''");
        string escapedLang = (langTag ?? "").Trim().Replace("'", "''");

        string psScript = $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {{ $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' }})[0]
function AwaitOp($winRtTask, $resultType) {{
    $netTask = $asTaskGeneric.MakeGenericMethod($resultType).Invoke($null, @($winRtTask))
    $netTask.Wait(-1) | Out-Null
    return $netTask.Result
}}
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
$null = [Windows.Globalization.Language, Windows.Globalization, ContentType=WindowsRuntime]

$file = AwaitOp ([Windows.Storage.StorageFile]::GetFileFromPathAsync('{escapedPath}')) ([Windows.Storage.StorageFile])
$stream = AwaitOp ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$decoder = AwaitOp ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
$bitmap = AwaitOp ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])

$engine = $null
$reqLang = '{escapedLang}'
if ($reqLang -and $reqLang -ne 'auto') {{
    $langObj = [Windows.Globalization.Language]::new($reqLang)
    if ([Windows.Media.Ocr.OcrEngine]::IsLanguageSupported($langObj)) {{
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($langObj)
    }}
}}
if (-not $engine) {{
    $avail = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages
    $ja = $avail | Where-Object {{ $_.LanguageTag -like 'ja*' }} | Select-Object -First 1
    if ($ja) {{ $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($ja) }}
}}
if (-not $engine) {{ $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }}
if (-not $engine) {{ throw 'No Windows OCR language pack available.' }}

$ocrRes = AwaitOp ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
Write-Output ('__LANG__:' + $engine.RecognizerLanguage.LanguageTag)
foreach ($line in $ocrRes.Lines) {{
    Write-Output $line.Text
}}
$stream.Dispose()
";

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc == null) return new OcrResult { Success = false, Error = "OCR プロセスを起動できませんでした。" };

            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync().ConfigureAwait(false);

            string stdout = await outTask.ConfigureAwait(false);
            string stderr = await errTask.ConfigureAwait(false);

            if (proc.ExitCode != 0)
            {
                return new OcrResult
                {
                    Success = false,
                    Error = string.IsNullOrWhiteSpace(stderr) ? $"OCR 終了コード {proc.ExitCode}" : stderr.Trim()
                };
            }

            var lines = stdout.Replace("\r\n", "\n").Split('\n');
            string detectedLang = "";
            var cleanedLines = new List<string>();
            foreach (var rawLine in lines)
            {
                if (rawLine.StartsWith("__LANG__:", StringComparison.Ordinal))
                {
                    detectedLang = rawLine["__LANG__:".Length..].Trim();
                    continue;
                }
                string trimmed = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                cleanedLines.Add(CjkSpaceRegex.Replace(trimmed, ""));
            }

            return new OcrResult
            {
                Success = true,
                Language = detectedLang,
                Text = string.Join(Environment.NewLine, cleanedLines)
            };
        }
        catch (Exception ex)
        {
            return new OcrResult { Success = false, Error = ex.Message };
        }
    }
}
