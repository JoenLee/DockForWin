using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class SideDrawerLayoutChecks
{
    private static object Field(object value, string name) => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static object? Call(object value, string name, params object[] args) => value.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(value, args);
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService(); DockWindow? dock = null; DesktopDrawerWindow? drawer = null; int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = new DockSettings { Theme = DockTheme.Custom, IconSize = 96, Animations = false,
                    AutoHide = false, HideOnDesktop = false, HideWhenFullscreen = false, Reflections = false, ShowRunningApps = false, ShowRecentApps = false };
                settings.Appearance.ShadowEnabled = false;
                int count = (int)Math.Ceiling(SystemParameters.WorkArea.Height / 96) + 12;
                for (int i = 0; i < count; i++) settings.Pins.Add(new PinnedItem { Name = "Layout fixture " + i,
                    Target = Path.Combine(directory, "fixture-" + i), ExecutablePath = Environment.ProcessPath! });
                var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "dock-data")), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(350);
                foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
                var plate = (DockSurface)Field(dock, "_surface"); var button = (FrameworkElement)Field(dock, "_drawerOrbButton");
                string drawerData = Path.Combine(directory, "drawer-data"); Directory.CreateDirectory(drawerData);
                foreach (DockEdge edge in new[] { DockEdge.Bottom, DockEdge.Right, DockEdge.Left, DockEdge.Bottom, DockEdge.Right })
                {
                    settings.Edge = edge; dock.RefreshSystemAppearance(); await Task.Delay(140);
                    var dpi = VisualTreeHelper.GetDpi(dock); var bounds = dock.DockPlateBounds;
                    var a = button.PointToScreen(new Point()); var b = button.PointToScreen(new Point(50, 50));
                    var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(dock).Handle).WorkingArea;
                    Console.WriteLine($"LAYOUT {edge}: plate={bounds}, orb={a}..{b}, area={area}, dpi={dpi.DpiScaleX}, fit={Field(dock, "_fitScale")}");
                    if (edge == DockEdge.Bottom)
                        Check(Math.Abs((a.Y + b.Y - bounds.Top - bounds.Bottom) / 2) < 2,
                            "bottom orb remains on the plate centerline after layout/orientation changes");
                    else
                    {
                        Check(Math.Abs((a.X + b.X - bounds.Left - bounds.Right) / 2) < 2 && Math.Abs(a.Y - bounds.Bottom - 20 * dpi.DpiScaleY) < 2,
                            "side orb is centered beneath Dock with the original gap: " + edge);
                        Check(a.Y >= area.Top && b.Y <= area.Bottom && (double)Field(dock, "_fitScale") < 1,
                            "long side Dock scales to reserve room for the entire orb: " + edge);
                    }
                    double expected = edge == DockEdge.Left ? 90 : edge == DockEdge.Right ? -90 : 0;
                    Check(Math.Abs(((RotateTransform)Field(dock, "_drawerArrowRotation")).Angle - expected) < .01,
                        "closed arrow points toward screen center: " + edge);
                    foreach (int width in new[] { 240, 440, 640, 840 })
                    {
                        File.WriteAllText(Path.Combine(drawerData, "desktop-drawer.json"), JsonSerializer.Serialize(new {
                            Initialized = true, Paths = Array.Empty<string>(), OriginalAttributes = new Dictionary<string, int>(), Width = width, Height = 720 }));
                        drawer = new DesktopDrawerWindow(dock, button, drawerData, icons); drawer.Show(); Call(drawer, "Reveal");
                        await Task.Delay(80); drawer.UpdateLayout();
                        var panel = (FrameworkElement)Field(drawer, "_panel");
                        var start = panel.PointToScreen(new Point()); var end = panel.PointToScreen(new Point(panel.ActualWidth, panel.ActualHeight));
                        double gap = edge == DockEdge.Left ? start.X - bounds.Right : edge == DockEdge.Right ? bounds.Left - end.X : bounds.Top - end.Y;
                        Check(Math.Abs(gap - dock.DrawerPanelGap * dpi.DpiScaleX) < 2,
                            "drawer uses the same near-Dock gap in " + edge + " at width " + width);
                        Check(Math.Abs(panel.ActualWidth - width) < .1 && Math.Abs(panel.ActualHeight - 720) < .1,
                            "drawer retains its width/height instead of rotating its proportions: " + edge + " " + width);
                        Check(start.X >= area.Left && end.X <= area.Right && start.Y >= area.Top && end.Y <= area.Bottom,
                            "expanded drawer stays within the work area: " + edge + " " + width);
                        drawer.Close(); drawer = null; dock.SetDrawerArrow(false);
                    }
                }
                settings.Edge = DockEdge.Bottom;
                foreach (double size in new[] { 24d, 72d, 32d, 64d, 48d, 72d })
                {
                    settings.IconSize = size; dock.RefreshSystemAppearance(); await Task.Delay(120);
                    var bounds = dock.DockPlateBounds;
                    var a = button.PointToScreen(new Point()); var b = button.PointToScreen(new Point(50, 50));
                    Check(Math.Abs((a.Y + b.Y - bounds.Top - bounds.Bottom) / 2) < 2,
                        "orb stays on the live plate centerline through repeated icon-size changes: " + size);
                }
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { drawer?.Close(); dock?.Close(); app.Shutdown(result); }
        };
        app.Run(); return result;
    }
}
