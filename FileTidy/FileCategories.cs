namespace ZenGadgets.FileTidy;

public static class FileCategories
{
    public const string OtherCategory = "その他";

    private static readonly Dictionary<string, string> ExtToCategory = BuildMap();

    private static Dictionary<string, string> BuildMap()
    {
        var groups = new Dictionary<string, string[]>
        {
            ["画像"] = new[] { "jpg", "jpeg", "png", "gif", "bmp", "webp", "svg", "ico", "tif", "tiff", "heic", "heif", "raw", "cr2", "nef", "arw", "psd", "ai", "eps", "avif" },
            ["書類"] = new[] { "pdf", "doc", "docx", "xls", "xlsx", "xlsm", "ppt", "pptx", "txt", "md", "rtf", "csv", "tsv", "odt", "ods", "odp", "epub", "pages", "numbers", "key", "one" },
            ["動画"] = new[] { "mp4", "mkv", "avi", "mov", "wmv", "flv", "webm", "m4v", "mpg", "mpeg", "ts", "3gp", "ogv" },
            ["音声"] = new[] { "mp3", "wav", "flac", "aac", "ogg", "m4a", "wma", "opus", "aiff", "mid", "midi" },
            ["圧縮"] = new[] { "zip", "rar", "7z", "tar", "gz", "bz2", "xz", "tgz", "lz", "cab", "iso", "dmg" },
            ["プログラム"] = new[] { "py", "js", "ts", "tsx", "jsx", "html", "htm", "css", "scss", "json", "yaml", "yml", "xml", "toml", "ini", "cfg", "sql", "sh", "bat", "ps1", "cmd", "c", "cpp", "h", "hpp", "cs", "java", "kt", "go", "rs", "rb", "php", "swift", "r", "ipynb" },
            ["実行ファイル"] = new[] { "exe", "msi", "msix", "appx", "dll", "apk", "jar" },
            ["フォント"] = new[] { "ttf", "otf", "woff", "woff2", "eot" },
            ["デザイン・3D"] = new[] { "fig", "sketch", "xd", "blend", "obj", "fbx", "stl", "3ds", "dae" }
        };

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (cat, exts) in groups)
        {
            foreach (string ext in exts)
                map[ext] = cat;
        }
        return map;
    }

    public static string GetCategory(string extensionWithOrWithoutDot)
    {
        string ext = extensionWithOrWithoutDot.Trim().TrimStart('.');
        if (string.IsNullOrEmpty(ext)) return OtherCategory;
        return ExtToCategory.TryGetValue(ext, out string? cat) ? cat : OtherCategory;
    }
}
