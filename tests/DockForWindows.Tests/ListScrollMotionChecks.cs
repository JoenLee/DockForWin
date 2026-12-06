using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DockForWindows.Views;

internal static class ListScrollMotionChecks
{
    [STAThread]
    internal static int Run()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var content = new Border { Height = 2000, Width = 200 };
        var viewer = new ScrollViewer { Content = content, CanContentScroll = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var bounce = new TranslateTransform(); content.RenderTransform = bounce;
        var motion = new ListScrollMotion(viewer, bounce);
        var window = new Window { Content = viewer, Width = 260, Height = 260,
            Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show(); window.UpdateLayout();
            if (viewer.ScrollableHeight <= 1000) throw new Exception("Scroll fixture has no extent.");
            void Frames(int count)
            {
                for (int i = 0; i < count; i++) { motion.Step(1d / 60); viewer.UpdateLayout(); }
            }
            motion.Scroll(-120); Frames(10);
            double down = viewer.VerticalOffset;
            if (down <= 0) throw new Exception("Wheel input did not scroll down.");
            Frames(10);
            if (viewer.VerticalOffset <= down) throw new Exception("Inertia stopped before settling.");
            double beforeReverse = viewer.VerticalOffset;
            motion.Scroll(120); Frames(5);
            if (viewer.VerticalOffset >= beforeReverse) throw new Exception("Reverse wheel input did not reverse motion.");
            motion.Stop(); viewer.ScrollToTop(); viewer.UpdateLayout();
            motion.Scroll(120); Frames(1);
            if (bounce.Y <= 0 || bounce.Y > 26) throw new Exception("Top edge did not produce bounded rebound.");
            Frames(600);
            if (bounce.Y != 0) throw new Exception("Edge rebound did not settle.");
            motion.Scroll(-120); motion.Stop();
            double stopped = viewer.VerticalOffset; Frames(5);
            if (viewer.VerticalOffset != stopped || bounce.Y != 0) throw new Exception("Stop left active scrolling or rebound.");
            Console.WriteLine("PASS shared vertical scroll: inertia, fast reverse, bounded edge rebound, settling and stop");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { motion.Stop(); window.Close(); app.Shutdown(); }
    }
}
