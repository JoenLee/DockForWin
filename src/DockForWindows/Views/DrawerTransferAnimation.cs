using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal static class DrawerTransferAnimation
{
    internal static Task Play(Window owner, ImageSource? source, Point from, Point to, bool collecting)
    {
        if (source is null || !owner.IsVisible) return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canvas = new Canvas();
        var overlay = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
            Topmost = true, IsHitTestVisible = false, Content = canvas, Left = -32000, Top = -32000, Width = 1, Height = 1 };
        ComposedPopupSurface.Attach(overlay,null);
        var image = new Image { Source = source, Width = 48, Height = 48, Stretch = Stretch.Uniform };
        var shift = new TranslateTransform(); var scale = new ScaleTransform(1, 1, 24, 24);
        var transform = new TransformGroup(); transform.Children.Add(scale); transform.Children.Add(shift); image.RenderTransform = transform;
        canvas.Children.Add(image);
        overlay.Closed += (_, _) => done.TrySetResult();
        overlay.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(overlay).Handle;
            ((HwndSource)PresentationSource.FromVisual(overlay)).AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                if (m == 0x84) { handled = true; return -1; }
                if (m == 0x21) { handled = true; return 3; }
                return 0;
            });
            var bounds = new Rect(from, to); bounds.Inflate(96, 96);
            NativeMethods.SetWindowPos(handle, -1, (int)Math.Floor(bounds.X), (int)Math.Floor(bounds.Y),
                Math.Max(1, (int)Math.Ceiling(bounds.Width)), Math.Max(1, (int)Math.Ceiling(bounds.Height)), 0x10);
        };
        overlay.Loaded += (_, _) =>
        {
            var dpi = VisualTreeHelper.GetDpi(overlay); var origin = canvas.PointToScreen(new Point());
            Canvas.SetLeft(image, (from.X - origin.X) / dpi.DpiScaleX - 24);
            Canvas.SetTop(image, (from.Y - origin.Y) / dpi.DpiScaleY - 24);
            double x = (to.X - from.X) / dpi.DpiScaleX, y = (to.Y - from.Y) / dpi.DpiScaleY;
            ControlMotion.To(scale, ScaleTransform.ScaleXProperty, collecting ? .35 : .92, speed: 2.4);
            ControlMotion.To(scale, ScaleTransform.ScaleYProperty, collecting ? .35 : .92, speed: 2.4);
            ControlMotion.To(image, UIElement.OpacityProperty, collecting ? .08 : .65, speed: 2.4,
                completed: Math.Abs(x) + Math.Abs(y) < .1 ? overlay.Close : null);
            ControlMotion.To(shift, TranslateTransform.XProperty, x, speed: 2.4, completed: Math.Abs(x) >= Math.Abs(y) && Math.Abs(x) > .05 ? overlay.Close : null);
            ControlMotion.To(shift, TranslateTransform.YProperty, y, speed: 2.4, completed: Math.Abs(y) > Math.Abs(x) ? overlay.Close : null);
        };
        try { overlay.Show(); }
        catch { overlay.Close(); done.TrySetResult(); }
        return done.Task;
    }
}
