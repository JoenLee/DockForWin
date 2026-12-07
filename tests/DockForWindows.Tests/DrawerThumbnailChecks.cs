using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Services;

internal static class DrawerThumbnailChecks
{
    internal static int Run(string directory) => CheckAsync(directory).GetAwaiter().GetResult();

    private static async Task<int> CheckAsync(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string red = Path.Combine(directory, "red-landscape.png"), blue = Path.Combine(directory, "blue-portrait.jpg");
            void Save(string path, int width, int height, bool redImage)
            {
                var pixels = new byte[width * height * 4];
                for (int i = 0; i < pixels.Length; i += 4) { pixels[i + (redImage ? 2 : 0)] = 255; pixels[i + 3] = 255; }
                var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                BitmapEncoder encoder = redImage ? new PngBitmapEncoder() : new JpegBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                using var stream = File.Create(path); encoder.Save(stream);
            }
            Save(red, 480, 240, true); Save(blue, 240, 480, false);
            using var icons = new IconService();
            async Task Check(string path, bool redImage)
            {
                var thumb = await icons.GetThumbnailAsync(path) as BitmapSource;
                if (thumb is null || !thumb.IsFrozen) throw new Exception("No transferable image thumbnail: " + path);
                if (redImage ? thumb.PixelWidth <= thumb.PixelHeight : thumb.PixelHeight <= thumb.PixelWidth)
                    throw new Exception("Thumbnail lost image aspect ratio: " + path);
                var bgra = new FormatConvertedBitmap(thumb, PixelFormats.Bgra32, null, 0);
                var pixel = new byte[4]; bgra.CopyPixels(new Int32Rect(thumb.PixelWidth / 2, thumb.PixelHeight / 2, 1, 1), pixel, 4, 0);
                if (redImage ? pixel[2] < 220 || pixel[0] > 35 : pixel[0] < 220 || pixel[2] > 35)
                    throw new Exception("Thumbnail shows a generic icon instead of the image pixels: " + path);
                using var unlocked = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Console.WriteLine("PASS real image pixels, aspect ratio, frozen cross-thread bitmap and released file: " + Path.GetFileName(path));
            }
            await Check(red, true); await Check(blue, false);
            using (var release = new ManualResetEventSlim())
            using (var cancellation = new CancellationTokenSource())
            {
                var blocker = icons.RunShellAsync(() => release.Wait(TimeSpan.FromSeconds(5)));
                var thumbnail = icons.GetThumbnailAsync(red, cancellation.Token);
                var icon = icons.GetAsync(new PinnedItem { Target = red, Kind = ItemKind.Document }, cancellation: cancellation.Token);
                cancellation.Cancel(); release.Set(); await blocker;
                async Task Canceled(Task task)
                {
                    try { await task; }
                    catch (OperationCanceledException) { return; }
                    throw new Exception("Canceled shell work still returned an image.");
                }
                await Canceled(thumbnail); await Canceled(icon);
                var cache = (System.Collections.Concurrent.ConcurrentDictionary<string, ImageSource>)typeof(IconService)
                    .GetField("_cache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(icons)!;
                if (cache.Count != 0) throw new Exception("Canceled icon work populated the cache.");
                Console.WriteLine("PASS canceled queued thumbnail and icon jobs do not return or cache stale images");
            }
            string invalid = Path.Combine(directory, "invalid.png"); File.WriteAllText(invalid, "invalid image fixture");
            if (await icons.GetThumbnailAsync(invalid) is not null) throw new Exception("Invalid image was presented as a valid thumbnail.");
            if (await icons.GetThumbnailAsync(Path.Combine(directory, "missing.png")) is not null) throw new Exception("Missing image was presented as a valid thumbnail.");
            if (await icons.GetAsync(new PinnedItem { Target = invalid, Kind = ItemKind.Document }) is null) throw new Exception("File icon fallback stopped working.");
            Console.WriteLine("PASS invalid or missing image returns no thumbnail; normal file icon fallback remains available");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
