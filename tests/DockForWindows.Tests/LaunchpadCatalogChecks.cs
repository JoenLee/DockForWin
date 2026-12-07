using System;
using DockForWindows.Services;
using DockForWindows.Views;

internal static class LaunchpadCatalogChecks
{
    internal static int Run()
    {
        if (LaunchpadCatalog.IsVisibleApp("Uninstall Photoshop", "uninstall.exe")) throw new Exception("Uninstaller shown");
        if (LaunchpadCatalog.IsVisibleApp("Audio Driver Setup", "setup.exe")) throw new Exception("Driver setup shown");
        if (LaunchpadCatalog.IsVisibleApp("磁盘清理", "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\\cleanmgr.exe")) throw new Exception("Windows administration tool shown");
        if (LaunchpadCatalog.IsVisibleApp("供应商资源", "https://example.com")) throw new Exception("Web shortcut shown");
        if (LaunchpadCatalog.IsVisibleApp("回收站", "::{645FF040-5081-101B-9F08-00AA002F954E}")) throw new Exception("Shell folder shown");
        if (!LaunchpadCatalog.IsVisibleApp("任务管理器", "taskmgr.exe")) throw new Exception("Task Manager hidden");
        if (!LaunchpadCatalog.IsVisibleApp("设备管理器", "devmgmt.msc")) throw new Exception("Device Manager hidden");
        if (LaunchpadCatalog.Classify("设备管理器", "devmgmt.msc") != "systemapps") throw new Exception("System category missing");
        if (LaunchpadCatalog.Classify("Microsoft Teams", "MicrosoftTeams_8wekyb3d8bbwe!App") != "microsoft") throw new Exception("Microsoft category missing");
        if (LaunchpadWindow.Initial("爱思助手") != "A" || LaunchpadWindow.Initial("微信") != "W") throw new Exception("Chinese app initials not alphabetic");
        Console.WriteLine("PASS launchpad filters setup and driver tools while keeping system and Microsoft apps");
        return 0;
    }
}
