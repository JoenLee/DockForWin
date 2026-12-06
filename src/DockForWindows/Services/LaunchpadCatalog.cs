using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using DockForWindows.Models;

namespace DockForWindows.Services;

internal sealed record LaunchpadApp(PinnedItem Pin, string Category);

internal static class LaunchpadCatalog
{
    internal static readonly (string Key, string Chinese, string English, string[] Terms)[] Categories =
    {
        ("microsoft", "微软应用", "Microsoft apps", Array.Empty<string>()),
        ("systemapps", "系统应用", "System apps", Array.Empty<string>()),
        ("office", "办公效率", "Productivity", new[] { "word", "excel", "onenote", "powerpoint", "office", "access", "notion", "wps", "outlook", "pdf", "onenote", "出版", "笔记" }),
        ("developer", "开发工具", "Development", new[] { "visual studio", "vscode", "dev-c++", "keil", "stm32", "codeblocks", "code::blocks", "powershell", "terminal", "python", "intellij", "pycharm", "opencode", "docker", "github", "git bash", "终端", "开发" }),
        ("web", "浏览与网络", "Web & network", new[] { "chrome", "msedge", "microsoft edge", "firefox", "brave", "opera", "browser", "easyconnect", "vpn", "浏览器" }),
        ("social", "社交通讯", "Communication", new[] { "wechat", "weixin", "微信", "tencent.qq", "qq", "teams", "telegram", "slack", "discord", "zoom", "钉钉", "飞书" }),
        ("media", "影音娱乐", "Media", new[] { "music", "spotify", "vlc", "video", "bilibili", "photoshop", "coreldraw", "blackmagic", "steam", "itunes", "audio", "player", "音乐", "哔哩", "视频", "游戏" }),
        ("system", "系统工具", "Utilities", new[] { "system32", "windows.", "microsoft.windows", "calculator", "settings", "task manager", "winrar", "7-zip", "控制面板", "设置", "计算器", "管理器", "工具" })
    };

    // Called on the application's shell STA. FolderItem.Path is the parsing identifier,
    // which can be a filesystem path, a shell namespace item or a desktop/packaged AUMID.
    internal static List<LaunchpadApp> Read(CancellationToken cancellation)
    {
        object? shell = null, folder = null, items = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!);
            folder = ((dynamic)shell!).NameSpace("shell:AppsFolder");
            if (folder is null) throw new InvalidOperationException("shell:AppsFolder");
            items = ((dynamic)folder).Items();
            int count = (int)((dynamic)items).Count;
            var apps = new Dictionary<string, LaunchpadApp>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                object? item = null;
                try
                {
                    item = ((dynamic)items).Item(i);
                    if (item is null) continue;
                    string name = ((string?)((dynamic)item).Name ?? "").Trim();
                    string path = (string?)((dynamic)item).Path ?? "";
                    if (name.Length == 0 || path.Length == 0) continue;
                    if (!IsVisibleApp(name, path)) continue;
                    bool file = Path.IsPathFullyQualified(path);
                    string target = file ? path : path.StartsWith("::{", StringComparison.Ordinal) ? "shell:" + path : "shell:AppsFolder\\" + path;
                    if (file && !File.Exists(path)) continue;
                    var pin = new PinnedItem { Id = target, Name = name, Target = target, AppUserModelId = file || path.StartsWith("::{") ? "" : path };
                    apps.TryAdd(target, new LaunchpadApp(pin, Classify(name, path)));
                }
                catch (COMException) { /* A package can disappear during enumeration. */ }
                finally { Release(item); }
            }
            return apps.Values.OrderBy(a => a.Pin.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        finally { Release(items); Release(folder); Release(shell); }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
    }

    internal static string Classify(string name, string path)
    {
        if (IsSystemApp(name, path)) return "systemapps";
        if (path.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("microsoft", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase)) return "microsoft";
        string haystack = name + " " + path;
        foreach (var category in Categories)
            if (category.Terms.Any(term => haystack.Contains(term, StringComparison.OrdinalIgnoreCase))) return category.Key;
        return "";
    }

    internal static bool IsVisibleApp(string name, string path)
    {
        if (IsSystemApp(name, path)) return true;
        if (path.StartsWith("::{", StringComparison.Ordinal) ||
            path.StartsWith("{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
        string value = name + " " + path;
        string[] excluded = { "uninstall", "uninstaller", "卸载", "驱动", "driver", "firmware", "固件", "runtime", "redistributable",
            "update service", "更新服务", "setup", "安装程序", "安装向导", "diagnostic", "诊断工具", "help viewer", "帮助查看器",
            "feedback hub", "反馈中心", "repair", "修复工具", "background service", "后台服务" };
        string[] systemTools = { "服务", "组件服务", "事件查看器", "注册表编辑器", "磁盘管理", "计算机管理",
            "Services", "Event Viewer", "Registry Editor", "Computer Management", "Application Verifier" };
        return !systemTools.Any(tool => string.Equals(name, tool, StringComparison.OrdinalIgnoreCase)) &&
            !path.EndsWith(".msc", StringComparison.OrdinalIgnoreCase) &&
            !excluded.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSystemApp(string name, string path)
    {
        string[] names = { "task manager", "任务管理器", "device manager", "设备管理器", "control panel", "控制面板",
            "settings", "设置", "calculator", "计算器", "file explorer", "文件资源管理器", "windows terminal", "终端" };
        return names.Any(term => string.Equals(name, term, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool Matches(LaunchpadApp app, string query)
    {
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(app.Pin.Name, query, options) >= 0 || compare.IndexOf(app.Pin.Target, query, options) >= 0;
    }
}
