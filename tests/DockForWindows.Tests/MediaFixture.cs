using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;

internal static class MediaFixture
{
    internal static MediaState Create()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) {
            dc.DrawRectangle(new LinearGradientBrush(Colors.Teal, Colors.MediumAquamarine, 135), null, new Rect(0, 0, 200, 200));
            dc.DrawEllipse(Brushes.PaleGoldenrod, null, new Point(130, 65), 33, 33);
        }
        var art = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); art.Render(visual);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(art));
        using var stream = new MemoryStream(); png.Save(stream);
        return new("Fixture song", "Fixture artist", true, true, true, true, stream.ToArray(), TimeSpan.FromSeconds(88), TimeSpan.FromSeconds(275), true);
    }
}
