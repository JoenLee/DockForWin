using System;
using System.IO;

namespace DockForWindows.Services;

internal static class DrawerFileCatalog
{
    private static readonly string[] CompoundExtensions = { ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst" };
    internal static string Category(string path, bool directory = false) => directory ? "文件夹" : Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".lnk" or ".url" => "快捷方式",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".heic" or ".heif" or ".avif" or ".tif" or ".tiff" or ".svg" or ".ico" or ".dng" or ".raw" or ".cr2" or ".cr3" or ".nef" or ".arw" => "图片",
        ".pdf" or ".doc" or ".docx" or ".docm" or ".dot" or ".dotx" or ".rtf" or ".odt" or ".xls" or ".xlsx" or ".xlsm" or ".xlsb" or ".csv" or ".ods" or ".ppt" or ".pptx" or ".pptm" or ".odp" or ".txt" or ".md" or ".tex" or ".epub" or ".mobi" or ".xps" => "文档",
        ".mp4" or ".mov" or ".mkv" or ".avi" or ".wmv" or ".webm" or ".m4v" or ".flv" or ".mpeg" or ".mpg" or ".ts" or ".mts" or ".m2ts" or ".3gp" or ".vob" => "视频",
        ".mp3" or ".m4a" or ".aac" or ".wav" or ".flac" or ".ogg" or ".opus" or ".wma" or ".aiff" or ".aif" or ".alac" or ".ape" or ".amr" or ".mid" or ".midi" => "音频",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".tgz" or ".zst" or ".cab" => "压缩包",
        ".exe" or ".msi" or ".msix" or ".appx" or ".msixbundle" or ".appxbundle" or ".apk" => "程序与安装包",
        ".c" or ".cpp" or ".h" or ".hpp" or ".cs" or ".py" or ".js" or ".jsx" or ".tsx" or ".java" or ".go" or ".rs" or ".html" or ".css" or ".json" or ".xml" or ".yaml" or ".yml" or ".toml" or ".ini" or ".cfg" or ".sql" or ".bat" or ".ps1" or ".sh" or ".ipynb" or ".lua" => "代码与配置",
        ".ttf" or ".otf" or ".woff" or ".woff2" => "字体",
        ".iso" or ".img" or ".vhd" or ".vhdx" or ".dmg" => "磁盘映像",
        _ => "其他文件"
    };

    internal static string Format(string path, bool directory = false)
    {
        if (directory) return "";
        foreach (string compound in CompoundExtensions)
            if (path.EndsWith(compound, StringComparison.OrdinalIgnoreCase)) return compound[1..].ToUpperInvariant();
        string extension = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return extension switch
        {
            "DOC" or "DOCX" or "DOCM" or "DOT" or "DOTX" => "Word · " + extension,
            "XLS" or "XLSX" or "XLSM" or "XLSB" => "Excel · " + extension,
            "PPT" or "PPTX" or "PPTM" => "PowerPoint · " + extension,
            "" => "无后缀",
            _ => extension
        };
    }

    internal static int CategoryOrder(string category) => category switch
    {
        "文件夹" => 0, "快捷方式" => 1, "图片" => 2, "文档" => 3, "视频" => 4, "音频" => 5, "压缩包" => 6,
        "程序与安装包" => 7, "代码与配置" => 8, "字体" => 9, "磁盘映像" => 10, _ => 11
    };

    internal static bool Matches(string path, string query)
    {
        query = query.Trim();
        string name = Path.GetFileName(path);
        return query.StartsWith(".", StringComparison.Ordinal) || query.StartsWith("*.", StringComparison.Ordinal)
            ? name.EndsWith(query.TrimStart('*'), StringComparison.OrdinalIgnoreCase)
            : name.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
