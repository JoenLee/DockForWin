using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class PopupLatencyChecks
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Field(object owner, string name) => owner.GetType().GetField(name, F)!.GetValue(owner)!;
    private static object? Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, F)!.Invoke(owner, args);
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var paths = Enumerable.Range(0, 200).Select(i => Path.Combine(directory, $"fixture-{i:D3}.txt")).ToArray();
        foreach (string path in paths) { File.WriteAllText(path, "Isolated popup latency fixture."); File.SetAttributes(path, FileAttributes.Hidden | FileAttributes.System); }
        File.WriteAllText(Path.Combine(directory, "desktop-drawer.json"), JsonSerializer.Serialize(new {
            Initialized = true, Paths = paths, OriginalAttributes = paths.ToDictionary(path => path, _ => 0), Width = 440, Height = 720 }));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService(); DockWindow? dock = null; Window? background = null;
        var results = new List<object>(); int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var area = SystemParameters.WorkArea;
                background = new Window { Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, Topmost = true, Background = Brushes.SlateGray };
                background.Show();
                var settings = new DockSettings { Theme = DockTheme.Glass, Animations = true, AutoHide = false, HideOnDesktop = false,
                    HideWhenFullscreen = false, ShowRunningApps = false, ShowRecentApps = false, GlassFrost = 1,
                    GlassIntensity = 1, GlassDistortion = 1, GlassTint = .25, GlassOpacity = 1 };
                var model = new DockViewModel(settings, new SettingsService(directory), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(1300);
                foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
                var preparedLaunchpad = (LaunchpadWindow)Field(dock, "_launchpad");
                var preparedDrawer = (DesktopDrawerWindow)Field(dock, "_desktopDrawer");
                foreach (var popup in new Window[] { preparedLaunchpad, preparedDrawer })
                {
                    if (popup.IsVisible || (bool)Field(Field(popup, "_glass"), "_started") || Field(popup, "_outside") is not null)
                        throw new Exception("Preparation starts visible UI, capture or an outside-click hook.");
                }
                if ((bool)Field(preparedDrawer, "_initialized"))
                    throw new Exception("Hidden drawer preparation touched desktop files.");
                Console.WriteLine("PASS prepared windows remain hidden without capture, outside hooks or desktop initialization");
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    if (repeat > 0)
                    {
                        preparedLaunchpad = (LaunchpadWindow)Field(dock, "_launchpad");
                        preparedLaunchpad.PrepareForOpen(backdrop: true); await Task.Delay(100);
                        if (preparedLaunchpad.IsVisible || !((DockPopupGlass)Field(preparedLaunchpad, "_glass")).HasBackdrop)
                            throw new Exception("Hover does not prepare an invisible launchpad backdrop.");
                    }
                    var launchPoint = new Point(System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Left + System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Width / 2d,
                        System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Top + System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea.Height / 2d);
                    var launchPixel = Pixel(launchPoint);
                    var clock = Stopwatch.StartNew(); dock.ToggleLaunchpad();
                    var launchpad = (LaunchpadWindow)Field(dock, "_launchpad");
                    await Measure("launchpad", repeat, launchpad, (FrameworkElement)Field(launchpad, "_stage"), clock,
                        () => launchpad.SetOpen(false), launchPoint, launchPixel);
                    await Task.Delay(200);
                    var button = (Border)Field(dock, "_drawerOrbButton");
                    preparedDrawer = (DesktopDrawerWindow)Field(dock, "_desktopDrawer");
                    if (repeat > 0) { preparedDrawer.PrepareForOpen(backdrop: true); await Task.Delay(100); }
                    var panel = (Grid)Field(preparedDrawer, "_panel");
                    var drawerPoint = panel.PointToScreen(new Point(panel.ActualWidth / 2, panel.ActualHeight * .6));
                    var drawerPixel = Pixel(drawerPoint);
                    clock.Restart();
                    button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                        { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                    var drawer = (DesktopDrawerWindow)Field(dock, "_desktopDrawer");
                    await Measure("drawer", repeat, drawer, drawer, clock, () => drawer.SetOpen(false), drawerPoint, drawerPixel);
                    await Task.Delay(200);
                }
                var canceledLaunchpad = (LaunchpadWindow)Call(dock, "EnsureLaunchpadWindow")!;
                canceledLaunchpad.PrepareForOpen(backdrop: true); canceledLaunchpad.ReleasePreparedBackdrop();
                await Task.Delay(100);
                if (((DockPopupGlass)Field(canceledLaunchpad, "_glass")).HasBackdrop || canceledLaunchpad.IsVisible)
                    throw new Exception("A canceled hover upload was still presented.");
                dock.ToggleLaunchpad(); dock.ToggleLaunchpad(); await Task.Delay(200);
                if (!(bool)Field(canceledLaunchpad, "_closed") || canceledLaunchpad.IsVisible)
                    throw new Exception("Closing the launchpad before its first frame resurrected it.");
                var canceledDrawer = (DesktopDrawerWindow)Call(dock, "EnsureDesktopDrawerWindow")!;
                canceledDrawer.ReleasePreparedBackdrop();
                var orbButton = (Border)Field(dock, "_drawerOrbButton");
                void ClickOrb() => orbButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                ClickOrb(); ClickOrb(); await Task.Delay(200);
                if (!(bool)Field(canceledDrawer, "_closed") || canceledDrawer.IsVisible)
                    throw new Exception("Closing the drawer before its first frame resurrected it.");
                Console.WriteLine("PASS canceled hover and immediate second click cannot reveal a dismissed popup");
                var watcher = new OutsideClickWatcher(app.Dispatcher, _ => { });
                var hook = Field(watcher, "_hook"); var thread = (System.Threading.Thread)Field(hook, "_thread");
                var disposal = Stopwatch.StartNew(); watcher.Dispose();
                if (disposal.ElapsedMilliseconds > 50) throw new Exception("Mouse hook disposal blocked the UI thread.");
                while (thread.IsAlive && disposal.ElapsedMilliseconds < 2000) await Task.Delay(1);
                if (thread.IsAlive) throw new Exception("Disposed mouse hook thread did not exit.");
                Console.WriteLine("PASS mouse hook disposal returns promptly and its native thread exits");
                File.WriteAllText(Path.Combine(directory, "latency.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { dock?.Close(); background?.Close(); app.Shutdown(result); }
        };
        static System.Drawing.Color Pixel(Point p)
        {
            using var bitmap = new System.Drawing.Bitmap(1, 1);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen((int)p.X, (int)p.Y, 0, 0, bitmap.Size);
            return bitmap.GetPixel(0, 0);
        }
        async Task Measure(string name, int repeat, Window window, FrameworkElement fade, Stopwatch clock, Action close, Point probe, System.Drawing.Color original)
        {
            double returned = clock.Elapsed.TotalMilliseconds;
            double seed = double.NaN;
            var glass = (DockPopupGlass)Field(window, "_glass");
            if (glass.Surface.Backdrop is not null) seed = returned;
            else glass.FirstFrameReady += () => seed = clock.Elapsed.TotalMilliseconds;
            while (fade.Opacity < .02 && clock.ElapsedMilliseconds < 5000) await Task.Delay(1);
            double first = clock.Elapsed.TotalMilliseconds;
            double firstPixel = double.NaN;
            do
            {
                var pixel = Pixel(probe);
                if (double.IsNaN(firstPixel) && Math.Max(Math.Abs(pixel.R - original.R), Math.Max(Math.Abs(pixel.G - original.G), Math.Abs(pixel.B - original.B))) >= 3)
                    firstPixel = clock.Elapsed.TotalMilliseconds;
                await Task.Delay(1);
            } while ((fade.Opacity < .9 || double.IsNaN(firstPixel)) && clock.ElapsedMilliseconds < 5000);
            double visible = clock.Elapsed.TotalMilliseconds;
            await Task.Delay(120);
            bool closed = false; window.Closed += (_, _) => closed = true;
            clock.Restart(); close(); double closeReturn = clock.Elapsed.TotalMilliseconds;
            while (fade.Opacity > .1 && !closed && clock.ElapsedMilliseconds < 5000) await Task.Delay(1);
            double faded = clock.Elapsed.TotalMilliseconds;
            while (!closed && clock.ElapsedMilliseconds < 5000) await Task.Delay(1);
            double gone = clock.Elapsed.TotalMilliseconds;
            if (!closed || first > 4900) throw new Exception("Popup did not complete its open/close lifecycle.");
            var row = new { Name = name, Repeat = repeat, HandlerReturnMs = returned, BackdropMs = seed,
                FirstMotionMs = first, FirstScreenChangeMs = firstPixel, Visible90Ms = visible, CloseReturnMs = closeReturn, Fade90Ms = faded, ClosedMs = gone };
            results.Add(row); Console.WriteLine(JsonSerializer.Serialize(row));
            File.WriteAllText(Path.Combine(directory, "latency.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
        }
        try { app.Run(); return result; }
        finally { foreach (string path in paths) if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
    }
}
