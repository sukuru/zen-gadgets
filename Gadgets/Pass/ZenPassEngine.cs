using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ZenGadgets.Gadgets.Pass;

public sealed class PassOptions
{
    public int Length { get; set; } = 16;
    public bool IncludeUpper { get; set; } = true;
    public bool IncludeLower { get; set; } = true;
    public bool IncludeDigits { get; set; } = true;
    public bool IncludeSymbols { get; set; } = true;
    public bool ExcludeAmbiguous { get; set; } = true;
}

public static class ZenPassEngine
{
    private const string UpperAll = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string LowerAll = "abcdefghijklmnopqrstuvwxyz";
    private const string DigitsAll = "0123456789";
    private const string SymbolsAll = "!@#$%^&*()-_=+[]{}?";
    private const string Ambiguous = "l1IO0o";

    public static string Generate(PassOptions opts)
    {
        int len = Math.Clamp(opts.Length, 4, 128);
        var groups = new List<string>();
        string Filter(string src) => opts.ExcludeAmbiguous
            ? new string(src.Where(c => !Ambiguous.Contains(c)).ToArray())
            : src;

        if (opts.IncludeUpper) groups.Add(Filter(UpperAll));
        if (opts.IncludeLower) groups.Add(Filter(LowerAll));
        if (opts.IncludeDigits) groups.Add(Filter(DigitsAll));
        if (opts.IncludeSymbols) groups.Add(SymbolsAll);

        if (groups.Count == 0) groups.Add(Filter(LowerAll));

        var pool = string.Concat(groups);
        var chars = new char[len];
        int pos = 0;

        // Guarantee at least one char from each selected group when length allows
        foreach (string g in groups)
        {
            if (pos >= len) break;
            chars[pos++] = g[RandomNumberGenerator.GetInt32(g.Length)];
        }
        while (pos < len)
        {
            chars[pos++] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }

        // Fisher-Yates shuffle using CSPRNG
        for (int i = len - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    public static (double Bits, string Label) EstimateStrength(string password)
    {
        if (string.IsNullOrEmpty(password)) return (0, "空");
        int pool = 0;
        if (password.Any(char.IsUpper)) pool += 26;
        if (password.Any(char.IsLower)) pool += 26;
        if (password.Any(char.IsDigit)) pool += 10;
        if (password.Any(c => !char.IsLetterOrDigit(c))) pool += 24;
        pool = Math.Max(pool, 10);

        double bits = password.Length * Math.Log2(pool);
        string label = bits >= 100 ? "非常に強力" : (bits >= 72 ? "強力" : (bits >= 48 ? "標準" : "弱い"));
        return (Math.Round(bits, 1), label);
    }

    public static string GenerateUuidV4() => Guid.NewGuid().ToString("D");

    public static string GeneratePassphrase(int words = 4)
    {
        string[] dict =
        {
            "zen", "pulse", "azure", "cloud", "cedar", "amber", "nova", "quartz",
            "river", "frost", "spark", "pixel", "orbit", "lunar", "echo", "prism",
            "swift", "maple", "crest", "cobalt", "bloom", "ridge", "flare", "horizon",
            "delta", "atlas", "coral", "vapor", "mist", "glint", "stone", "zenith"
        };
        int count = Math.Clamp(words, 3, 10);
        var parts = new string[count];
        for (int i = 0; i < count; i++)
            parts[i] = dict[RandomNumberGenerator.GetInt32(dict.Length)];
        return string.Join("-", parts) + "-" + RandomNumberGenerator.GetInt32(10, 99);
    }
}
