using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class FrontendMemoryChecks
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Field(object owner, string name) => owner.GetType().GetField(name, Private)!.GetValue(owner)!;
    private static object? Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, Private)!.Invoke(owner, args);
    private static int Nodes(DependencyObject value)
    {
        int count = 1;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(value); i++) count += Nodes(VisualTreeHelper.GetChild(value, i));
        return count;
    }
    private static string ImageHash(System.Drawing.Bitmap bitmap)
    {
        var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try { var bytes = new byte[Math.Abs(data.Stride) * bitmap.Height]; Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); return Convert.ToHexString(SHA256.HashData(bytes)); }
        finally { bitmap.UnlockBits(data); }
    }
    private static string Screenshot(FrameworkElement element, string path)
    {
        var a = element.PointToScreen(new Point()); var b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        using var bitmap = new System.Drawing.Bitmap((int)Math.Round(b.X - a.X), (int)Math.Round(b.Y - a.Y));
        using (var drawing = System.Drawing.Graphics.FromImage(bitmap)) drawing.CopyFromScreen((int)a.X, (int)a.Y, 0, 0, bitmap.Size);
        bitmap.Save(path); return ImageHash(bitmap);
    }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService();
        DockWindow? dock = null; DesktopDrawerWindow? drawer = null; LaunchpadWindow? launchpad = null; Window? glassWindow = null;
        int result = 1; var metrics = new Dictionary<string, object>();
        var files = Enumerable.Range(0, 200).Select(i => Path.Combine(directory, "entry-" + i.ToString("D3") + ".txt")).ToArray();
        foreach (string file in files) File.WriteAllText(file, "Isolated memory benchmark fixture.");
        File.WriteAllText(Path.Combine(directory, "desktop-drawer.json"), JsonSerializer.Serialize(new {
            Initialized = true, Paths = files, OriginalAttributes = files.ToDictionary(path => path, _ => 0), Width = 840, Height = 720 }));
        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = new DockSettings { Theme = DockTheme.Custom, AutoHide = false, HideOnDesktop = false,
                    HideWhenFullscreen = false, Animations = false, Reflections = false, ShowRunningApps = false, ShowRecentApps = false };
                settings.Appearance.ShadowEnabled = false;
                var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "dock-data")), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(200);
                foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
                var tiny = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 180, 100, 30, 255 }, 4); tiny.Freeze();
                drawer = new DesktopDrawerWindow(dock, (FrameworkElement)Field(dock, "_drawerOrbButton"), directory, icons);
                var cache = (Dictionary<string, ImageSource?>)Field(drawer, "_iconCache"); foreach (string path in files) cache[path] = tiny;
                drawer.Show(); Call(drawer, "Reveal"); await Task.Delay(1400); drawer.UpdateLayout();
                var panel = (FrameworkElement)Field(drawer, "_panel");
                var image = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, PixelFormats.Pbgra32); image.Render(panel);
                var raw = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(raw, image.PixelWidth * 4, 0);
                metrics["DrawerPixels"] = Convert.ToHexString(SHA256.HashData(raw));
                Call(drawer, "Reload"); drawer.UpdateLayout(); await Task.Delay(50);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 8; i++) { Call(drawer, "Reload"); drawer.UpdateLayout(); }
                metrics["DrawerReloadAllocatedBytes"] = GC.GetAllocatedBytesForCurrentThread() - before;
                await Task.Delay(80); metrics["DrawerRetainedManagedBytes"] = GC.GetTotalMemory(true);

                var apps = Enumerable.Range(0, 600).Select(i => new LaunchpadApp(new PinnedItem {
                    Name = "Application " + i.ToString("D3"), Target = Path.Combine(directory, "app-" + i) }, "system")).ToList();
                launchpad = new LaunchpadWindow(dock, System.Windows.Forms.Screen.PrimaryScreen!, settings, model, new LaunchService(), apps, _ => { });
                var appCache = (Dictionary<string, ImageSource?>)Field(launchpad, "_iconCache"); foreach (var entry in apps) appCache[entry.Pin.Target] = tiny;
                Call(launchpad, "ToggleView"); var rows = (StackPanel)Field(launchpad, "_listRows");
                rows.Measure(new Size(800, double.PositiveInfinity)); rows.Arrange(new Rect(0, 0, 800, rows.DesiredSize.Height));
                metrics["LaunchpadVisibleListNodes"] = Nodes(rows); await Task.Delay(50);
                metrics["LaunchpadVisibleListManagedBytes"] = GC.GetTotalMemory(true);
                Call(launchpad, "ToggleView"); await Task.Delay(80);
                metrics["LaunchpadHiddenListNodes"] = Nodes(rows);
                metrics["LaunchpadHiddenListManagedBytes"] = GC.GetTotalMemory(true);
                launchpad.Close(); launchpad = null; drawer.Close(); drawer = null;

                var surface = new DockSurface { Width = 360, Height = 160, UseGlass = true, Fill = Brushes.White, GlassOpacity = 1,
                    GlassIntensity = .8, GlassDistortion = .65, GlassFrost = 1, GlassTint = 0, Radius = 56, StrokeWidth = 0 };
                glassWindow = new Window { Width = 440, Height = 240, Left = 120, Top = 120, WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false, ShowActivated = false, Topmost = true, Background = Brushes.DarkSlateGray, Content = surface };
                glassWindow.Show(); glassWindow.UpdateLayout();
                var origin = surface.PointToScreen(new Point()); var dpi = VisualTreeHelper.GetDpi(surface);
                const int pad = 100; int width = (int)Math.Ceiling(surface.ActualWidth * dpi.DpiScaleX) + pad * 2, height = (int)Math.Ceiling(surface.ActualHeight * dpi.DpiScaleY) + pad * 2;
                var pixels = new byte[width * height * 4];
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) { int p = (y * width + x) * 4; pixels[p] = (byte)(x % 251); pixels[p + 1] = (byte)(y % 239); pixels[p + 2] = (byte)((x / 11 + y / 13) % 2 == 0 ? 40 : 220); pixels[p + 3] = 255; }
                var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4); frame.Freeze();
                surface.BackdropScreenBounds = new Rect(origin.X - pad, origin.Y - pad, width, height); surface.Backdrop = frame; await Task.Delay(300);
                var configure = typeof(DockSurface).GetMethod("ConfigureBackdrop", Private)!; object[] args = { surface.RenderSize };
                configure.Invoke(surface, args); before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 600; i++) configure.Invoke(surface, args);
                metrics["GlassRefreshAllocatedBytes"] = GC.GetAllocatedBytesForCurrentThread() - before;
                before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 2000; i++) AdaptiveGlassAppearance.SampleLuminance(frame, new Int32Rect(10, 10, 80, 40));
                metrics["LuminanceAllocatedBytes"] = GC.GetAllocatedBytesForCurrentThread() - before;
                var hashes = new Dictionary<string, string>();
                foreach (var test in new[] { (false, 1d, 56d), (true, 1d, 56d), (true, 0d, 100d), (false, 0d, 0d) })
                {
                    surface.ConstrainFrostToOutline = test.Item1; surface.GlassFrost = test.Item2; surface.Radius = test.Item3;
                    surface.InvalidateVisual(); await Task.Delay(250);
                    string key = $"glass-{test.Item1}-{test.Item2.ToString(CultureInfo.InvariantCulture)}-{test.Item3.ToString(CultureInfo.InvariantCulture)}";
                    hashes[key] = Screenshot(surface, Path.Combine(directory, key + ".png"));
                }
                metrics["GlassPixels"] = hashes;
                using var process = Process.GetCurrentProcess(); metrics["ProcessPrivateBytes"] = process.PrivateMemorySize64;
                File.WriteAllText(Path.Combine(directory, "metrics.json"), JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine(JsonSerializer.Serialize(metrics)); result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { launchpad?.Close(); drawer?.Close(); glassWindow?.Close(); dock?.Close(); app.Shutdown(result); }
        };
        try { app.Run(); return result; }
        finally { foreach (string file in files) if (File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } }
    }
}
