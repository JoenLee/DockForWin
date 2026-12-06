using System;
using DockForWindows.Views;

internal static class WindowPreviewLayoutChecks
{
    internal static int Run()
    {
        double portrait = WindowPreviewStack.ImageWidth(.75, 76);
        double standard = WindowPreviewStack.ImageWidth(1.4, 76);
        double wide = WindowPreviewStack.ImageWidth(2, 76);
        if (!(portrait < standard && standard < wide)) throw new Exception("Preview width must follow window aspect ratio.");
        if (WindowPreviewStack.ImageWidth(1.4, 48) >= standard) throw new Exception("Preview must shrink with available screen span.");
        Console.WriteLine("PASS preview width follows visible window ratio and scales down at screen edges");
        return 0;
    }
}
