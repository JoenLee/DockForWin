using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
namespace DockForWindows.Views;

// The same DWM alpha path as Control Center, without a GPU readback for every frame.
internal static class ComposedPopupSurface
{
    [StructLayout(LayoutKind.Sequential)] private struct Margins { public int Left, Right, Top, Bottom; }
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    internal static void Attach(Window window, DockSurface? surface)
    {
        if (!ControlCenterWindow.ComposedTransparency || window.ResizeMode != ResizeMode.NoResize) return;
        window.AllowsTransparency = false;
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var source = HwndSource.FromHwnd(handle);
            if (source?.CompositionTarget is not { } target) return;
            target.BackgroundColor = Colors.Transparent;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(handle, ref margins);
            int none = 1;
            DwmSetWindowAttribute(handle, 33, ref none, 4);
            int border = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(handle, 34, ref border, 4);
            nint Hit(nint h, int message, nint w, nint l, ref bool handled)
            {
                if (message != 0x84 || handled) return 0;
                long packed = l.ToInt64();
                var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
                if (!Contains(window, surface, screen)) { handled = true; return -1; }
                return 0;
            }
            // Existing orb and resize hooks get first refusal.
            window.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => { if (!source.IsDisposed) source.AddHook(Hit); });
        };
    }

    internal static bool Contains(Window window, DockSurface? surface, Point screen)
    {
        if (!window.IsHitTestVisible) return false;
        if (surface is { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } && PresentationSource.FromVisual(surface) is not null)
        {
            var point = surface.PointFromScreen(screen);
            if (DockSurface.CreateGeometry(surface.RenderSize, surface.Radius, 0, surface.CornerExponent).FillContains(point)) return true;
        }
        var local = window.PointFromScreen(screen);
        if (!new Rect(window.RenderSize).Contains(local)) return false;
        for (var hit = window.InputHitTest(local) as DependencyObject; hit is not null && hit != window; hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : null)
            if (hit is ButtonBase or Thumb or Slider or TextBoxBase or DockTile) return true;
        return false;
    }
}
