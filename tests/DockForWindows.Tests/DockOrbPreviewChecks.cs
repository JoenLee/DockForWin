using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class DockOrbPreviewChecks
{
    private static object Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    private static object? Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, args);
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); Console.WriteLine("PASS " + message); }

    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService();
        DockWindow? dock = null; WindowPreviewStack? preview = null;
        int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = new DockSettings { Theme = DockTheme.Custom, AutoHide = false, HideOnDesktop = false,
                    HideWhenFullscreen = false, Animations = true, Reflections = false, ShowRunningApps = false, ShowRecentApps = false };
                settings.Appearance.ShadowEnabled = false;
                var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "isolated-data")), icons);
                var tracker = new WindowTracker(app.Dispatcher);
                dock = new DockWindow(model, tracker); dock.Show();
                await Task.Delay(350);
                foreach (string timer in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, timer)).Stop();
                var orb = (Window)Field(dock, "_drawerOrb");
                var glass = (DockPopupGlass)Field(dock, "_drawerOrbGlass");
                var plate = (DockSurface)Field(dock, "_surface");
                var button = (FrameworkElement)Field(dock, "_drawerOrbButton");

                var custom = settings.Copy(); custom.Appearance.BackgroundColor = "#DDEEFF";
                custom.Appearance.BorderThickness = 2; custom.Appearance.BorderOpacity = .7;
                custom.Appearance.ShadowEnabled = true; custom.Appearance.ShadowBlur = 18;
                dock.PreviewGlass(custom); await Task.Delay(100);
                Check(((SolidColorBrush)glass.Surface.Fill!).Color == ((SolidColorBrush)plate.Fill!).Color &&
                    glass.Surface.StrokeWidth == plate.StrokeWidth && glass.Surface.Effect is DropShadowEffect shadow && shadow.BlurRadius == 18,
                    "orb follows Dock custom background, border and shadow in live preview");
                var liquid = custom.Copy(); liquid.Theme = DockTheme.Glass; liquid.GlassFrost = .42;
                liquid.GlassDistortion = .71; liquid.GlassIntensity = .8; liquid.GlassOpacity = .73;
                liquid.GlassHighlight = .64; liquid.GlassHighlightWidth = 3.2; liquid.GlassTint = .21;
                dock.PreviewGlass(liquid);
                Check(glass.Surface.GlassFrost == plate.GlassFrost && glass.Surface.GlassDistortion == plate.GlassDistortion &&
                    glass.Surface.GlassIntensity == plate.GlassIntensity && glass.Surface.GlassOpacity == plate.GlassOpacity &&
                    glass.Surface.GlassHighlight == plate.GlassHighlight && glass.Surface.GlassHighlightWidth == plate.GlassHighlightWidth &&
                    glass.Surface.GlassTintColor == plate.GlassTintColor && glass.Surface.FusedOptics == plate.FusedOptics,
                    "orb follows Dock glass settings, refraction boost and rendering path");
                if (!SystemParameters.HighContrast && !SystemParameters.IsRemoteSession)
                    Check((bool)Field(glass, "_wantsGlass"), "switching a solid orb to glass enables background capture");
                dock.CancelPreview(); await Task.Delay(100);
                Check(!glass.Surface.UseGlass && glass.Surface.Backdrop is null &&
                    ((SolidColorBrush)glass.Surface.Fill!).Color == ((SolidColorBrush)plate.Fill!).Color,
                    "cancel restores original orb material without retaining a glass frame");
                var scale = (ScaleTransform)Field(dock, "_drawerOrbScale");
                Point center = button.PointToScreen(new Point(25, 25));
                ControlMotion.Stop(scale, ScaleTransform.ScaleXProperty, 1.08);
                ControlMotion.Stop(scale, ScaleTransform.ScaleYProperty, 1.08);
                Check((button.PointToScreen(new Point(25, 25)) - center).Length < .01, "orb hover retains its circle center");
                Call(dock, "SetDrawerOrbHover", false);
                Call(dock, "SetDrawerDropExpanded", true);
                Call(dock, "CheckDrawerDrop");
                Check(!(bool)Field(dock, "_drawerDropExpanded") && !((DispatcherTimer)Field(dock, "_drawerDropWatch")).IsEnabled,
                    "cancelled or abandoned file drag retracts the collection panel and stops its watcher");
                var picture = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
                foreach (bool collecting in new[] { true, false })
                {
                    var flight = DrawerTransferAnimation.Play(dock, picture, new Point(-2000, -2000), new Point(-1800, -1900), collecting);
                    if (await Task.WhenAny(flight, Task.Delay(3000)) != flight) throw new Exception("File transfer animation did not release its overlay.");
                    await flight;
                }
                Check(true, "collect and restore animations complete and release their overlay windows");

                var strip = (Panel)Field(dock, "_strip");
                Check(strip.Children.Count > 1 && DockStrip.GetIsSeparator(strip.Children[1]), "launchpad is separated from the following Dock items by the shared divider");
                preview = new WindowPreviewStack(dock, strip, DockEdge.Bottom, () => { });
                var popup = (Window)Field(preview, "_popup");
                var previewGlass = (DockPopupGlass)Field(preview, "_glass");
                Type cardType = typeof(WindowPreviewStack).GetNestedType("PreviewCard", BindingFlags.NonPublic)!;
                FrameworkElement Card() => (FrameworkElement)Activator.CreateInstance(cardType, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { preview }, null)!;
                var left = Card(); var right = Card(); left.Width = right.Width = 240;
                ((TextBlock)Field(left, "_title")).Text = "Local contrast left";
                ((TextBlock)Field(right, "_title")).Text = "Local contrast right";
                var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(left); row.Children.Add(right);
                popup.Content = row; popup.Width = 480; popup.Height = 180; popup.Left = -30000; popup.Top = -30000;
                popup.Opacity = 1; popup.Show(); popup.UpdateLayout();
                double dpi = VisualTreeHelper.GetDpi(popup).DpiScaleX;
                int width = (int)Math.Ceiling(popup.ActualWidth * dpi), height = (int)Math.Ceiling(popup.ActualHeight * dpi);
                var origin = popup.PointToScreen(new Point());
                previewGlass.Surface.UseGlass = true; previewGlass.Surface.GlassOpacity = 1;
                previewGlass.Surface.GlassTint = 0; previewGlass.Surface.GlassTintColor = Colors.Transparent;
                previewGlass.Surface.BackdropScreenBounds = new Rect(origin.X, origin.Y, width, height);
                void Contrast(bool reversed, double time)
                {
                    var pixels = new byte[width * height * 4];
                    for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                    {
                        int i = (y * width + x) * 4; byte v = (x < width / 2) ^ reversed ? (byte)0 : (byte)255;
                        pixels[i] = pixels[i + 1] = pixels[i + 2] = v; pixels[i + 3] = 255;
                    }
                    previewGlass.Surface.Backdrop = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                    for (int i = 0; i < 35; i++) { Call(left, "UpdateContrast", time + i * .1); Call(right, "UpdateContrast", time + i * .1); }
                }
                Color Ink(object card) => ((SolidColorBrush)((TextBlock)Field(card, "_title")).Foreground).Color;
                Contrast(false, 0);
                Check(Ink(left) == Colors.White && Ink(right) == Colors.Black, "each preview title uses its own dark or light background");
                Contrast(true, 10);
                Check(Ink(left) == Colors.Black && Ink(right) == Colors.White, "preview titles switch black and white when backgrounds change");
                previewGlass.Surface.GlassTint = 1;
                double veiled = previewGlass.ObserveLuminance(new AdaptiveGlassAppearance(), (TextBlock)Field(left, "_title"), 50, synchronize: true);
                Check(veiled < .3, "contrast calculation darkens the black glass veil instead of adding white");
                Call(left, "UpdateContrast", 50d);
                Check(Ink(left) == Colors.White, "a bright capture under a dark glass veil keeps a visible white glyph");
                previewGlass.Surface.GlassOpacity = 0;
                previewGlass.Surface.GlassTintColor = Color.FromArgb(128, 0, 0, 0);
                double colored = previewGlass.ObserveLuminance(new AdaptiveGlassAppearance(), (TextBlock)Field(left, "_title"), 51, synchronize: true);
                Check(Math.Abs(colored - (1 - 128 / 255d)) < .01, "colored surface tint follows its actual overlay alpha even with transparent refraction");
                var currentFrame = previewGlass.Surface.Backdrop;
                typeof(DockPopupGlass).GetField("_wantsGlass", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(previewGlass, true);
                NativeMethods.GetWindowRect(new WindowInteropHelper(popup).Handle, out var native);
                var stale = new GlassBackdropService.PixelFrame(new byte[16], 2, 2, true);
                var oldRequest = new System.Drawing.Rectangle(native.Left - 100, native.Top, native.Right - native.Left, native.Bottom - native.Top);
                Check(!(bool)Call(previewGlass, "Present", stale, oldRequest, dpi)! && ReferenceEquals(currentFrame, previewGlass.Surface.Backdrop),
                    "a sample from the popup's old location cannot overwrite its current backdrop");
                preview.Dispose(); preview = null;

                if (!SystemParameters.HighContrast && !SystemParameters.IsRemoteSession)
                {
                    var hiddenWindow = new Window { Width = 120, Height = 120, Left = -30000, Top = -30000,
                        Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                    var hiddenGlass = new DockPopupGlass(hiddenWindow, liquid, new Palette(liquid));
                    try
                    {
                        hiddenWindow.Show(); hiddenGlass.Start();
                        Check((bool)Field(hiddenGlass, "_busy"), "an initially transparent popup starts capturing its first glass frame");
                    }
                    finally { hiddenGlass.Dispose(); hiddenWindow.Close(); }
                }
                settings.AutoHide = settings.HideOnDesktop = true;
                foreach (DockEdge edge in new[] { DockEdge.Bottom, DockEdge.Left, DockEdge.Right })
                {
                    settings.Edge = edge; dock.PositionDock(); await Task.Delay(80);
                    var root = (FrameworkElement)Field(dock, "_root");
                    Point before = button.PointToScreen(new Point(25, 25));
                    if (edge == DockEdge.Bottom)
                    {
                        var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(dock).Handle).WorkingArea;
                        var a = plate.PointToScreen(new Point());
                        var b = button.PointToScreen(new Point(50, 25));
                        Check(Math.Abs((a.X + b.X) / 2 - (area.Left + area.Width / 2d)) < 2,
                            "Dock and orb are horizontally centered as one group");
                    }
                    Call(dock, "SetHidden", true); await Task.Delay(120);
                    Check(Math.Abs(orb.Opacity - root.Opacity) < .001 && !orb.IsHitTestVisible && !dock.DrawerOrbContains(before),
                        "orb fades with Dock and releases its hit area while hiding: " + edge);
                    Point during = button.PointToScreen(new Point(25, 25));
                    Check(edge == DockEdge.Bottom ? during.Y > before.Y : edge == DockEdge.Left ? during.X < before.X : during.X > before.X,
                        "orb slides with Dock in the correct direction: " + edge);
                    await Task.Delay(450); Check(orb.Opacity == 0, "orb is fully transparent when Dock is hidden: " + edge);
                    // Moving the native window can raise MouseLeave and arm auto-hide again.
                    // This assertion measures the explicit reveal, independently of its idle timeout.
                    ((DispatcherTimer)Field(dock, "_hideDelay")).Stop();
                    Call(dock, "SetHidden", false); await Task.Delay(600);
                    Check(orb.Opacity == 1 && orb.IsHitTestVisible && (button.PointToScreen(new Point(25, 25)) - before).Length < 2,
                        "orb restores visibility and its original position: " + edge);
                }
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { preview?.Dispose(); dock?.Close(); app.Shutdown(result); }
        };
        app.Run(); return result;
    }
}
