using System;
using System.Reflection;
using DockForWindows.Views;

internal static class LaunchpadPageMotionChecks
{
    internal static int Run()
    {
        var step = typeof(LaunchpadWindow).GetMethod("StepPage", BindingFlags.NonPublic | BindingFlags.Static)!;
        double position = 0, velocity = 0;
        for (int frame = 0; frame < 90; frame++)
        {
            object[] state = { position, velocity, 1d, 1d / 60, 1d };
            step.Invoke(null, state);
            double next = (double)state[0];
            if (next < position || next > 1.00001) throw new Exception("Middle-page motion must approach without rebounding.");
            position = next; velocity = (double)state[1];
        }
        if (Math.Abs(position - 1) > .01) throw new Exception("Page spring did not settle.");
        for (int frame = 0; frame < 90; frame++)
        {
            object[] state = { position, velocity, 0d, 1d / 60, 1d };
            step.Invoke(null, state);
            position = (double)state[0]; velocity = (double)state[1];
            if (position < -.00001 || position > 1.00001) throw new Exception("Reverse motion must stay between pages.");
        }
        if (Math.Abs(position) > .01) throw new Exception("Reverse page spring did not settle.");
        Console.WriteLine("PASS launchpad page spring follows Atrium response and settles without middle-page rebound");
        return 0;
    }
}
