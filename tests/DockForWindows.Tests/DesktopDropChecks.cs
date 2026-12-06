using System;
using System.IO;
using System.Runtime.InteropServices;
using DockForWindows.Services;

internal static class DesktopDropChecks
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(uint action, uint flags, string path, nint reserved);
    internal static int Run()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Dock-drop-check-" + Guid.NewGuid().ToString("N") + ".tmp");
        string second = path + ".second";
        try
        {
            File.WriteAllText(path, "Temporary Dock desktop positioning check.");
            SHChangeNotify(2, 0x1005, path, 0);
            var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
            var target = new DesktopIconPlacement.PixelPoint(area.Left + area.Width * 2 / 3, area.Top + area.Height * 2 / 3);
            using var icons = new IconService();
            var actual = icons.RunShellAsync(() => DesktopIconPlacement.Place(new[] { path }, target)).GetAwaiter().GetResult()[0];
            if (Math.Abs(actual.X - target.X) > 180 || Math.Abs(actual.Y - target.Y) > 180)
                throw new Exception($"Explorer positioned the icon at {actual.X},{actual.Y}, expected near {target.X},{target.Y}.");
            Console.WriteLine($"PASS real Explorer desktop icon positioned near the requested drop: target={target.X},{target.Y}, actual={actual.X},{actual.Y}");
            File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System);
            SHChangeNotify(0x2000, 0x1005, path, 0);
            File.SetAttributes(path, FileAttributes.Normal);
            SHChangeNotify(0x2000, 0x1005, path, 0);
            File.WriteAllText(second, "Second temporary positioning fixture."); SHChangeNotify(2, 0x1005, second, 0);
            var edge = new DesktopIconPlacement.PixelPoint(area.Right - 25, area.Bottom - 25);
            var group = icons.RunShellAsync(() => DesktopIconPlacement.Place(new[] { path, second }, edge)).GetAwaiter().GetResult();
            if (group[0].X == group[1].X && group[0].Y == group[1].Y) throw new Exception("Restored group overlaps at the screen edge.");
            foreach (var point in group)
                if (point.X < area.Left || point.X >= area.Right || point.Y < area.Top || point.Y >= area.Bottom)
                    throw new Exception("Restored group escaped the target monitor.");
            Console.WriteLine("PASS restored hidden item and multiple icons stay distinct inside the monitor at an edge drop");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(second)) File.Delete(second);
            SHChangeNotify(4, 0x1005, second, 0);
            SHChangeNotify(4, 0x1005, path, 0);
        }
    }
}
