using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DockForWindows.Views;

internal static class DockHoverContinuityChecks
{
    internal static int Run()
    {
        var strip = new DockStrip { IconSize = 48, Gap = 8, Magnification = 1.5, Animate = false };
        var launcher = new Border(); DockStrip.SetIsMagnifiable(launcher, false);
        strip.Children.Add(launcher); strip.Children.Add(new Border()); strip.Children.Add(new Border());
        strip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        strip.Arrange(new Rect(new Point(), strip.DesiredSize));
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var bounds = (Rect[])typeof(DockStrip).GetField("_iconBounds", flags)!.GetValue(strip)!;
        var update = typeof(DockStrip).GetMethod("UpdatePointer", flags)!;
        var pointer = typeof(DockStrip).GetField("_pointer", flags)!;
        var centers = (double[])typeof(DockStrip).GetField("_centers", flags)!.GetValue(strip)!;
        for (int i = 0; i < bounds.Length; i++)
            if (Math.Abs(centers[i] - (bounds[i].Left + bounds[i].Width / 2)) > .001) throw new Exception("Wave peak is offset from its icon.");
        double y = bounds[1].Top + bounds[1].Height / 2;
        update.Invoke(strip, new object[] { new Point(centers[0], y) });
        if (!double.IsNaN((double)pointer.GetValue(strip)!)) throw new Exception("Launchpad button must not trigger magnification.");
        double[] positions = { centers[1], (bounds[1].Right + bounds[2].Left) / 2, centers[2] };
        if (bounds[1].Right >= bounds[2].Left) throw new Exception("Test requires a gap between icons.");
        foreach (double x in positions)
        {
            update.Invoke(strip, new object[] { new Point(x, y) });
            if (Math.Abs((double)pointer.GetValue(strip)! - x) > .001) throw new Exception("Hover wave jumped or reset while crossing icons.");
        }
        update.Invoke(strip, new object[] { new Point(centers[1], y) });
        typeof(DockStrip).GetMethod("Frame", flags)!.Invoke(strip, new object?[] { null, EventArgs.Empty });
        var scales = (double[])typeof(DockStrip).GetField("_scales", flags)!.GetValue(strip)!;
        if (scales[0] != 1 || Math.Abs(scales[1] - strip.Magnification) > .001 || scales[2] >= scales[1])
            throw new Exception("Pointed icon must be the wave peak, while launchpad stays at size 1.");
        strip.ResetHover();
        double scale = 1, velocity = 0;
        for (int i = 0; i < 8; i++) scale = DockMath.Spring(scale, 1.45, ref velocity, 1d / 60, .36);
        double beforeRelease = scale;
        scale = DockMath.Spring(scale, 1, ref velocity, 1d / 60, .46);
        if (scale < beforeRelease - .01) throw new Exception("Icon return snapped instead of retaining its upward motion.");
        for (int i = 0; i < 90; i++) scale = DockMath.Spring(scale, 1, ref velocity, 1d / 60, .46);
        if (Math.Abs(scale - 1) > .001 || Math.Abs(velocity) > .01) throw new Exception("Icon did not settle back to its resting size.");
        Console.WriteLine("PASS launchpad stays still; wave peak is centered on the pointed icon and crosses gaps continuously");
        return 0;
    }
}
