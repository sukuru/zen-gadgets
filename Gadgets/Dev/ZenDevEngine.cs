using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ZenGadgets.Gadgets.Dev;

public static class ZenDevEngine
{
    private static readonly JsonSerializerOptions PrettyJsonOpts = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions MinifyJsonOpts = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static (bool Ok, string Output) FormatJson(string input, bool minify = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(input ?? "");
            string res = JsonSerializer.Serialize(doc.RootElement, minify ? MinifyJsonOpts : PrettyJsonOpts);
            return (true, res);
        }
        catch (Exception ex)
        {
            return (false, $"JSON 構文エラー: {ex.Message}");
        }
    }

    public static string EncodeBase64(string input) => Convert.ToBase64String(Encoding.UTF8.GetBytes(input ?? ""));

    public static (bool Ok, string Output) DecodeBase64(string input)
    {
        try
        {
            byte[] raw = Convert.FromBase64String((input ?? "").Trim());
            return (true, Encoding.UTF8.GetString(raw));
        }
        catch (Exception ex)
        {
            return (false, $"Base64 デコードエラー: {ex.Message}");
        }
    }

    public static string EncodeUrl(string input) => Uri.EscapeDataString(input ?? "");

    public static (bool Ok, string Output) DecodeUrl(string input)
    {
        try
        {
            return (true, Uri.UnescapeDataString(input ?? ""));
        }
        catch (Exception ex)
        {
            return (false, $"URL デコードエラー: {ex.Message}");
        }
    }

    public static string ComputeTextHashes(string input)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(input ?? "");
        string sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string sha1 = Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();
        string md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
        return $"UTF-8 Bytes : {bytes.Length}\r\nSHA-256     : {sha256}\r\nSHA-1       : {sha1}\r\nMD5         : {md5}";
    }

    public static (bool Ok, string Sha256, string Sha1, string Md5, long SizeBytes, string Report) ComputeFileHashes(string path)
    {
        try
        {
            if (!File.Exists(path))
                return (false, "", "", "", 0, "ファイルが見つかりません。");

            long len = new FileInfo(path).Length;
            string s256, s1, m5;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                s256 = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                fs.Position = 0;
                s1 = Convert.ToHexString(SHA1.HashData(fs)).ToLowerInvariant();
                fs.Position = 0;
                m5 = Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
            }
            string report = $"File    : {Path.GetFileName(path)} ({len:N0} bytes)\r\nSHA-256 : {s256}\r\nSHA-1   : {s1}\r\nMD5     : {m5}";
            return (true, s256, s1, m5, len, report);
        }
        catch (Exception ex)
        {
            return (false, "", "", "", 0, $"ハッシュ計算エラー: {ex.Message}");
        }
    }

    public static string ConvertTimestamp(string input)
    {
        string trimmed = (input ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            var now = DateTimeOffset.Now;
            return $"現在時刻:\r\nLocal      : {now:yyyy-MM-dd HH:mm:ss zzz}\r\nUTC        : {now.ToUniversalTime():yyyy-MM-dd HH:mm:ss}Z\r\nUnix (sec) : {now.ToUnixTimeSeconds()}\r\nUnix (ms)  : {now.ToUnixTimeMilliseconds()}";
        }

        if (long.TryParse(trimmed, out long num))
        {
            DateTimeOffset dto = Math.Abs(num) >= 1_000_000_000_000L
                ? DateTimeOffset.FromUnixTimeMilliseconds(num)
                : DateTimeOffset.FromUnixTimeSeconds(num);
            return $"Local      : {dto.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}\r\nUTC        : {dto.ToUniversalTime():yyyy-MM-dd HH:mm:ss}Z\r\nUnix (sec) : {dto.ToUnixTimeSeconds()}\r\nUnix (ms)  : {dto.ToUnixTimeMilliseconds()}";
        }

        if (DateTimeOffset.TryParse(trimmed, out var parsed))
        {
            return $"Local      : {parsed.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}\r\nUTC        : {parsed.ToUniversalTime():yyyy-MM-dd HH:mm:ss}Z\r\nUnix (sec) : {parsed.ToUnixTimeSeconds()}\r\nUnix (ms)  : {parsed.ToUnixTimeMilliseconds()}";
        }

        return "Unix秒 / ミリ秒 または日時文字列（例: 2026-12-16 17:00）を入力してください。";
    }

    public static string DeduplicateLines(string input)
    {
        var lines = (input ?? "").Replace("\r\n", "\n").Split('\n');
        return string.Join(Environment.NewLine, lines.Distinct(StringComparer.Ordinal));
    }

    public static string SortLines(string input)
    {
        var lines = (input ?? "").Replace("\r\n", "\n").Split('\n');
        return string.Join(Environment.NewLine, lines.OrderBy(l => l, StringComparer.OrdinalIgnoreCase));
    }
}
