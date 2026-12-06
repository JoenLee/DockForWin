using System;

namespace DockForWindows.Models;

public sealed class LaunchpadOptions
{
    public ControlCenterMaterialMode MaterialMode { get; set; } = ControlCenterMaterialMode.LiquidGlass;
    public double Intensity { get; set; } = .55;
    public double Distortion { get; set; } = .65;
    public double Frost { get; set; } = .1;
    public double Opacity { get; set; } = 1;
    public double Tint { get; set; } = .06;
    public double WidthPercent { get; set; } = 62;
    public double HeightPercent { get; set; } = 66;

    public LaunchpadOptions Copy() => (LaunchpadOptions)MemberwiseClone();

    public void Normalize()
    {
        if (!Enum.IsDefined(MaterialMode)) MaterialMode = ControlCenterMaterialMode.LiquidGlass;
        Intensity = Unit(Intensity, .55);
        Distortion = Unit(Distortion, .65);
        Frost = Unit(Frost, .1);
        Opacity = Unit(Opacity, 1);
        Tint = Math.Min(.25, Unit(Tint, .06));
        WidthPercent = Range(WidthPercent, 40, 90, 62);
        HeightPercent = Range(HeightPercent, 40, 90, 66);
    }

    private static double Unit(double value, double fallback) => Range(value, 0, 1, fallback);
    private static double Range(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}
