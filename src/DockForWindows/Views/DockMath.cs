using System;

namespace DockForWindows.Views;

public static class DockMath
{
    public static double Scale(double distance, double radius, double strength)
    {
        if (radius <= 0 || distance >= radius) return 1;
        double t = Math.Clamp(distance / radius, 0, 1);
        return 1 + (Math.Clamp(strength, 1, 1.8) - 1) * (1 + Math.Cos(Math.PI * t)) / 2;
    }
    public static double Step(double current, double target, double elapsedSeconds)
        => target + (current - target) * Math.Exp(-15.5 * Math.Max(0, elapsedSeconds));

    public static double Spring(double current, double target, ref double velocity, double elapsedSeconds, double response)
    {
        double dt = Math.Clamp(elapsedSeconds, 0, .05);
        double omega = 2 * Math.PI / response;
        double offset = current - target;
        double motion = velocity + omega * offset;
        double decay = Math.Exp(-omega * dt);
        velocity = decay * (velocity - omega * motion * dt);
        return target + decay * (offset + motion * dt);
    }
}
