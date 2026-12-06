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

internal static class DrawerResizeContinuityChecks
{
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Window? window = null; int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var host = new Grid();
                var panel = new Grid { Width = 440, Height = 440, HorizontalAlignment = HorizontalAlignment.Right };
                var surface = new DockSurface {
                    UseGlass = true, Fill = Brushes.White, GlassOpacity = 1, GlassIntensity = 1, GlassDistortion = 1,
                    GlassTint = 0, GlassGrain = 0, GlassHighlight = 0, GlassSideDarkness = 0,
                    Radius = 16, ConstrainFrostToOutline = true, FusedOptics = true, ScreenAlignedBackdrop = true };
                panel.Children.Add(surface); host.Children.Add(panel);
                window = new Window { Left = 120, Top = 110, Width = 880, Height = 480, WindowStyle = WindowStyle.None,
                    Topmost = true, ShowInTaskbar = false, Background = Brushes.Black, Content = host };
                window.Show(); window.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(surface); var origin = host.PointToScreen(new Point());
                int w = (int)Math.Ceiling(host.ActualWidth * dpi.DpiScaleX) + 160, h = (int)Math.Ceiling(host.ActualHeight * dpi.DpiScaleY) + 160;
                var pixels = new byte[w * h * 4];
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                { int p = (y * w + x) * 4; pixels[p] = (byte)(128 + 120 * Math.Sin(x * .18)); pixels[p + 1] = (byte)(128 + 120 * Math.Sin(y * .13)); pixels[p + 2] = 80; pixels[p + 3] = 255; }
                var frame = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4); frame.Freeze();
                surface.BackdropScreenBounds = new Rect(origin.X - 80, origin.Y - 80, w, h); surface.Backdrop = frame;
                var point = host.PointToScreen(new Point(host.ActualWidth - 120, host.ActualHeight / 2));
                using var bitmap = new System.Drawing.Bitmap(24, 24);
                byte[] Sample()
                {
                    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen((int)point.X, (int)point.Y, 0, 0, bitmap.Size);
                    var sample = new byte[24 * 24];
                    for (int y = 0; y < 24; y++) for (int x = 0; x < 24; x++) sample[y * 24 + x] = bitmap.GetPixel(x, y).B;
                    return sample;
                }
                foreach (double frost in new[] { 0d, .81, 1d })
                {
                    surface.GlassFrost = frost; panel.Width = 440; surface.InvalidateVisual(); await Task.Delay(400);
                    var expected = Sample(); var errors = new List<int>(); var complete = new TaskCompletionSource();
                    int index = 0; var clock = Stopwatch.StartNew();
                    EventHandler handler = (_, _) =>
                    {
                        var sample = Sample(); errors.Add(sample.Zip(expected, (a, b) => Math.Abs(a - b)).Max());
                        panel.Width = 540 + 260 * Math.Sin(clock.Elapsed.TotalSeconds * 5);
                        surface.Radius = 200 * 35.2 / Math.Min(panel.Width, panel.Height);
                        surface.InvalidateVisual();
                        // Match the popup's background upload while layout is continuously changing.
                        if (index % 2 == 0) surface.Backdrop = frame;
                        if (++index == 100) complete.TrySetResult();
                    };
                    CompositionTarget.Rendering += handler;
                    try { await complete.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
                    finally { CompositionTarget.Rendering -= handler; }
                    Console.WriteLine($"CONTINUOUS frost={frost}: maxError={errors.Max()}, unstable={errors.Count(e => e > 1)}/{errors.Count}");
                    File.WriteAllLines(Path.Combine(directory, $"frost-{frost}.txt"), errors.Select(e => e.ToString()));
                    if (errors.Max() > 1) throw new Exception("Continuous resizing moves the stationary backdrop patch.");
                }
                window.Close(); window = null;
                await CheckLiveDrawer(directory, frame);
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { window?.Close(); app.Shutdown(result); }
        };
        app.Run(); return result;
    }
    private static async Task CheckLiveDrawer(string directory, BitmapSource pattern)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object Field(object owner, string name) => owner.GetType().GetField(name, flags)!.GetValue(owner)!;
        var cursor = System.Windows.Forms.Cursor.Position;
        var area = SystemParameters.WorkArea;
        var background = new Window { Left = area.Left + 10, Top = area.Top + 10, Width = area.Width - 20, Height = area.Height - 20,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, Topmost = true, Background = new ImageBrush(pattern) { Stretch = Stretch.Fill } };
        using var icons = new IconService(); DockWindow? dock = null; DesktopDrawerWindow? drawer = null;
        try
        {
            background.Show();
            var settings = new DockSettings { Theme = DockTheme.Glass, Animations = false, AutoHide = false,
                HideOnDesktop = false, HideWhenFullscreen = false, Reflections = false, ShowRecentApps = false, ShowRunningApps = false,
                GlassIntensity = 1, GlassDistortion = 1, GlassFrost = 1, GlassOpacity = 1, GlassTint = 0 };
            var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "data")), icons);
            dock = new DockWindow(model, new WindowTracker(Application.Current.Dispatcher)); dock.Show(); await Task.Delay(250);
            foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
            string state = Path.Combine(directory, "drawer"); Directory.CreateDirectory(state);
            File.WriteAllText(Path.Combine(state, "desktop-drawer.json"), JsonSerializer.Serialize(new {
                Initialized = true, Paths = Array.Empty<string>(), OriginalAttributes = new Dictionary<string, int>(), Width = 440, Height = 720 }));
            drawer = new DesktopDrawerWindow(dock, (FrameworkElement)Field(dock, "_drawerOrbButton"), state, icons);
            drawer.Show(); await Task.Delay(2200);
            var glass = (DockPopupGlass)Field(drawer, "_glass");
            if (!(bool)Field(glass, "_firstFrameReady")) throw new Exception("Live drawer has not captured a real backdrop frame.");
            var panel = (Grid)Field(drawer, "_panel"); var grip = (Border)Field(drawer, "_resizeGrip");
            var point = panel.PointToScreen(new Point(panel.ActualWidth - 120, panel.ActualHeight * .6));
            using var bitmap = new System.Drawing.Bitmap(24, 24);
            byte[] Sample()
            {
                using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) graphics.CopyFromScreen((int)point.X, (int)point.Y, 0, 0, bitmap.Size);
                var bytes = new byte[576]; for (int y = 0; y < 24; y++) for (int x = 0; x < 24; x++) bytes[y * 24 + x] = bitmap.GetPixel(x, y).B;
                return bytes;
            }
            var expected = Sample(); var errors = new List<int>();
            var gripPoint = grip.PointToScreen(new Point(20, 20));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)gripPoint.X, (int)gripPoint.Y);
            typeof(DesktopDrawerWindow).GetMethod("BeginResize", flags)!.Invoke(drawer,
                new object[] { grip, new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent } });
            int index = 0; var complete = new TaskCompletionSource();
            EventHandler handler = (_, _) =>
            {
                if (index % 40 == 0)
                {
                    double width = new[] { 840d, 240d, 640d, 440d }[index / 40];
                    typeof(DesktopDrawerWindow).GetField("_targetWidth", flags)!.SetValue(drawer, width);
                    ((StackPanel)Field(drawer, "_items")).Width = width - 40;
                }
                errors.Add(Sample().Zip(expected, (a, b) => Math.Abs(a - b)).Max());
                if (++index == 160) complete.TrySetResult();
            };
            CompositionTarget.Rendering += handler;
            try { await complete.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
            finally { CompositionTarget.Rendering -= handler; }
            Console.WriteLine($"LIVE DRAWER: maxError={errors.Max()}, unstable={errors.Count(e => e > 2)}/{errors.Count}");
            File.WriteAllLines(Path.Combine(directory, "live-drawer.txt"), errors.Select(e => e.ToString()));
            if (errors.Max() > 2) throw new Exception("Live background capture still drifts during the drawer's resize animation.");
        }
        finally { drawer?.Close(); dock?.Close(); background.Close(); System.Windows.Forms.Cursor.Position = cursor; }
    }
}
