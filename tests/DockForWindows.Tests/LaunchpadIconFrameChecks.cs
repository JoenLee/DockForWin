using System;
using System.Windows;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Views;

internal static class LaunchpadIconFrameChecks
{
    internal static int Run()
    {
        const int size = 256;
        var pixels = new byte[size * size * 4];
        void Set(int x, int y, byte blue, byte green, byte red)
        { int p = (y * size + x) * 4; pixels[p] = blue; pixels[p + 1] = green; pixels[p + 2] = red; pixels[p + 3] = 255; }
        for (int p = 20; p <= 235; p++)
            for (int t = 0; t < 2; t++) { Set(p, 20 + t, 110, 110, 110); Set(p, 235 - t, 110, 110, 110); Set(20 + t, p, 110, 110, 110); Set(235 - t, p, 110, 110, 110); }
        for (int y = 105; y < 151; y++) for (int x = 105; x < 151; x++) Set(x, y, 0, 40, 235);
        var source = BitmapSource.Create(size, size, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, pixels, size * 4);
        var result = (BitmapSource)IconPresentation.Normalize(source, ItemKind.Application, false)!;
        var frame = new byte[size * size * 4]; result.CopyPixels(frame, size * 4, 0);
        bool transparent = frame[(16 * size + 16) * 4 + 3] == 0;
        bool iconVisible = frame[(128 * size + 128) * 4 + 3] > 200;
        if (!transparent || !iconVisible) throw new Exception("Sparse icon frame must disappear while the icon remains visible.");
        Console.WriteLine("PASS sparse icon frame removed; center retained");
        return 0;
    }
}
