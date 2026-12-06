using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class FrontendStabilityChecks
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Field(object owner, string name) => owner.GetType().GetField(name, F)!.GetValue(owner)!;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService();
        DockWindow? dock = null; LaunchpadWindow? launchpad = null; Window? window = null; SettingsWindow? settingsWindow = null;
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var surface = new DockSurface { Width = 440, Height = 220, HorizontalAlignment = HorizontalAlignment.Right,
                    UseGlass = true, Fill = Brushes.White, GlassOpacity = 1, GlassFrost = 0, GlassTint = 0, GlassGrain = 0,
                    GlassIntensity = 0, GlassDistortion = 0, GlassHighlight = 0, GlassSideDarkness = 0,
                    ConstrainFrostToOutline = true, FusedOptics = true, ScreenAlignedBackdrop = true, Radius = 16 };
                var host = new Grid(); host.Children.Add(surface);
                window = new Window { Left = 150, Top = 150, Width = 740, Height = 260, WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false, Topmost = true, Background = Brushes.Black, Content = host };
                window.Show(); window.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(surface); var origin = host.PointToScreen(new Point());
                int w = (int)Math.Ceiling(host.ActualWidth * dpi.DpiScaleX) + 160, h = (int)Math.Ceiling(host.ActualHeight * dpi.DpiScaleY) + 160;
                var pixels = new byte[w * h * 4];
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                { int p = (y * w + x) * 4; pixels[p] = (byte)(128 + 120 * Math.Sin(x * .3)); pixels[p + 1] = (byte)(128 + 120 * Math.Sin(y * .2)); pixels[p + 2] = 80; pixels[p + 3] = 255; }
                var frame = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4); frame.Freeze();
                surface.BackdropScreenBounds = new Rect(origin.X - 80, origin.Y - 80, w, h); surface.Backdrop = frame;
                await Task.Delay(350);
                foreach (double frost in new[] { 0d, .81, 1d })
                {
                surface.GlassFrost = frost; surface.GlassIntensity = surface.GlassDistortion = 1;
                var samples = new List<int>();
                foreach (double width in new[] { 240d, 440, 500.2, 550.4, 640, 610.1, 500.7, 440 })
                {
                    surface.Width = width; surface.InvalidateVisual(); window.UpdateLayout(); await Task.Delay(80);
                    var point = host.PointToScreen(new Point(host.ActualWidth - 150, host.ActualHeight / 2));
                    using var bitmap = new System.Drawing.Bitmap(1, 1);
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen((int)point.X, (int)point.Y, 0, 0, bitmap.Size);
                    samples.Add(bitmap.GetPixel(0, 0).B);
                }
                Console.WriteLine($"Fixed screen pixel during resize, frost={frost}: " + string.Join(",", samples));
                Check(samples.Max() - samples.Min() <= 1, "resizing the pane does not move the fixed backdrop pixel");
                }
                var spring = typeof(DesktopDrawerWindow).GetMethod("Spring", BindingFlags.Static | BindingFlags.NonPublic)!;
                double value = 440, velocity = 0;
                foreach (double target in new[] { 840d, 240d, 640d, 440d })
                {
                    double start = value;
                    for (int i = 0; i < 180; i++)
                    {
                        object[] state = { value, velocity, target, i % 2 == 0 ? 1d / 144 : 1d / 60 };
                        spring.Invoke(null, state); value = (double)state[0]; velocity = (double)state[1];
                        CheckBounds(value >= Math.Min(start, target) - .001 && value <= Math.Max(start, target) + .001);
                    }
                    Check(Math.Abs(value - target) < .001, "drawer size settles without oscillation at " + target);
                }
                static void CheckBounds(bool valid) { if (!valid) throw new Exception("Resize spring overshot its target."); }
                window.Close(); window = null;

                var settings = new DockSettings { Theme = DockTheme.Glass, Animations = false, AutoHide = false,
                    HideOnDesktop = false, HideWhenFullscreen = false, ShowRunningApps = false, ShowRecentApps = false,
                    GlassOpacity = .64, GlassIntensity = .73, GlassDistortion = .83, GlassFrost = .41 };
                settings.Launchpad.WidthPercent = 90; settings.Launchpad.HeightPercent = 90;
                var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "data")), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(150);
                launchpad = new LaunchpadWindow(dock, System.Windows.Forms.Screen.PrimaryScreen!, settings, model, new LaunchService(), new(), _ => { });
                var glass = (DockPopupGlass)Field(launchpad, "_glass");
                Check(glass.Surface.GlassOpacity == settings.GlassOpacity && glass.Surface.GlassIntensity == settings.GlassIntensity &&
                    glass.Surface.GlassDistortion == settings.GlassDistortion && glass.Surface.GlassFrost == settings.GlassFrost,
                    "launchpad uses Dock opacity, refraction and frost rather than its legacy options");
                glass.SeedFromScreenOnStart = false; typeof(DockPopupGlass).GetField("_busy", F)!.SetValue(glass, true);
                launchpad.Show(); await Task.Delay(260);
                Check(((Grid)Field(launchpad, "_stage")).Opacity == 0, "cold launch stays transparent beyond the former black-flash deadline");
                var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea; double scale = VisualTreeHelper.GetDpi(dock).DpiScaleX;
                Check(Math.Abs(launchpad.Width - (area.Width / scale * .5 + 20)) < 1 && Math.Abs(launchpad.Height - (area.Height / scale * .6 + 20)) < 1,
                    "launchpad stays at the current 50% by 60% specification even with legacy size settings");
                typeof(DockPopupGlass).GetField("_busy", F)!.SetValue(glass, false);
                await Task.Delay(1800);
                Check((bool)Field(glass, "_firstFrameReady") && ((Grid)Field(launchpad, "_stage")).Opacity == 1,
                    "launchpad reveals after a real backdrop frame arrives");
                launchpad.Close(); launchpad = null;
                settingsWindow = new SettingsWindow(dock, new Palette(settings));
                var shell = typeof(SettingsWindow).BaseType!;
                var tabs = (Array)shell.GetField("Tabs", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                Check(tabs.Length == 4 && !tabs.Cast<object>().Any(tab => tab.ToString()!.Contains("launchpad")), "settings navigation has no independent launchpad tab");
                settingsWindow.Show();
                var pageHost = (SettingsPageHost)shell.GetField("_pages", F)!.GetValue(settingsWindow)!;
                foreach (var (index, key) in new[] { (0, "appearance"), (1, "control-center"), (2, "general"), (3, "introduce") })
                {
                    shell.GetMethod("NavigateTab", F)!.Invoke(settingsWindow, new object[] { index });
                    Check(pageHost.CurrentKey == key, "remaining settings tab opens its correct page: " + key);
                }
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { settingsWindow?.ClosePermanently(); launchpad?.Close(); window?.Close(); dock?.Close(); app.Shutdown(result); }
        };
        app.Run(); return result;
    }
}
