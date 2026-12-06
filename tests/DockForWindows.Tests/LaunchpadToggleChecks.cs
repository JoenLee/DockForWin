using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class LaunchpadToggleChecks
{
    private const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);
    private static object Field(object owner, string name) => owner.GetType().GetField(name, F)!.GetValue(owner)!;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "desktop-drawer.json"), JsonSerializer.Serialize(new {
            Initialized = true, Paths = Array.Empty<string>(), OriginalAttributes = new Dictionary<string, int>(), Width = 440, Height = 720 }));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService(); DockWindow? dock = null; Window? background = null;
        var cursor = System.Windows.Forms.Cursor.Position; bool down = false; int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var area = SystemParameters.WorkArea;
                background = new Window { Left = area.Left, Top = area.Top, Width = area.Width, Height = area.Height,
                    WindowStyle = WindowStyle.None, ShowInTaskbar = false, Topmost = true, Background = Brushes.SlateGray };
                background.Show();
                var settings = new DockSettings { Theme = DockTheme.Glass, Animations = true, AutoHide = false, HideOnDesktop = false,
                    HideWhenFullscreen = false, ShowRunningApps = false, ShowRecentApps = false };
                var model = new DockViewModel(settings, new SettingsService(directory), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(1100);
                foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
                var button = (FrameworkElement)Field(dock, "_launchpadButton");
                async Task Click(int hold = 35)
                {
                    var p = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    SetCursorPos((int)p.X, (int)p.Y); await Task.Delay(120);
                    mouse_event(2, 0, 0, 0, 0); down = true; await Task.Delay(hold); mouse_event(4, 0, 0, 0, 0); down = false;
                }
                await Click(); await Task.Delay(650);
                var first = (LaunchpadWindow)Field(dock, "_launchpad");
                Check(first.IsVisible && !first.Dismissing, "first native click opens launchpad");
                await Click(); await Task.Delay(650);
                Check(!first.IsVisible && !dock.IsLaunchpadOpen, "second native click closes launchpad without reopening on mouse-up");
                await Click(); await Task.Delay(650);
                var second = (LaunchpadWindow)Field(dock, "_launchpad");
                Check(second.IsVisible && !second.Dismissing, "third native click opens launchpad again");
                var point = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                SetCursorPos((int)point.X, (int)point.Y); await Task.Delay(100);
                mouse_event(2, 0, 0, 0, 0); down = true; await Task.Delay(700);
                Check(second.IsVisible && !second.Dismissing, "holding the launcher does not trigger outside-click or deactivation dismissal");
                mouse_event(4, 0, 0, 0, 0); down = false; await Task.Delay(650);
                Check(!second.IsVisible && !dock.IsLaunchpadOpen, "releasing a held second click closes exactly once");
                await Click(); await Task.Delay(650);
                var third = (LaunchpadWindow)Field(dock, "_launchpad");
                var outside = background.PointToScreen(new Point(30, 70));
                SetCursorPos((int)outside.X, (int)outside.Y); await Task.Delay(50);
                mouse_event(2, 0, 0, 0, 0); down = true; mouse_event(4, 0, 0, 0, 0); down = false;
                await Task.Delay(650);
                Check(!third.IsVisible && !dock.IsLaunchpadOpen, "clicking a real outside window still dismisses launchpad");
                await Click(); await Task.Delay(650);
                var fourth = (LaunchpadWindow)Field(dock, "_launchpad");
                background.Activate(); await Task.Delay(650);
                Check(!fourth.IsVisible && !dock.IsLaunchpadOpen, "keyboard-style focus change still dismisses while the pointer remains over the launcher");
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { if (down) mouse_event(4, 0, 0, 0, 0); dock?.Close(); background?.Close(); System.Windows.Forms.Cursor.Position = cursor; app.Shutdown(result); }
        };
        app.Run(); return result;
    }
}
