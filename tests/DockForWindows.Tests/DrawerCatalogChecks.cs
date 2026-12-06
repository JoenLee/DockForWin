using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;
using DockForWindows.Views;

internal static class DrawerCatalogChecks
{
    internal static int Run()
    {
        foreach (var item in new[] {
            ("a.PDF", "文档", "PDF"), ("a.docx", "文档", "Word · DOCX"), ("a.xlsx", "文档", "Excel · XLSX"),
            ("a.pptx", "文档", "PowerPoint · PPTX"), ("a.MOV", "视频", "MOV"), ("a.mp4", "视频", "MP4"),
            ("a.m4a", "音频", "M4A"), ("a.mp3", "音频", "MP3"), ("a.flac", "音频", "FLAC"),
            ("a.zip", "压缩包", "ZIP"), ("a.rar", "压缩包", "RAR"), ("a.tar.GZ", "压缩包", "TAR.GZ"),
            ("a.png", "图片", "PNG"), ("a.heic", "图片", "HEIC"), ("a.json", "代码与配置", "JSON"),
            ("a.msi", "程序与安装包", "MSI"), ("a.ttf", "字体", "TTF"), ("a.iso", "磁盘映像", "ISO"),
            ("a.xyz", "其他文件", "XYZ"), ("README", "其他文件", "无后缀") })
        {
            if (DrawerFileCatalog.Category(item.Item1) != item.Item2 || DrawerFileCatalog.Format(item.Item1) != item.Item3)
                throw new Exception("Wrong category or format: " + item.Item1);
        }
        if (DrawerFileCatalog.Category("folder.pdf", true) != "文件夹" || DrawerFileCatalog.Format("folder.pdf", true) != "")
            throw new Exception("A folder name was treated as a file suffix.");
        if (!DrawerFileCatalog.Matches("实验报告.PDF", "报告") || !DrawerFileCatalog.Matches("实验报告.PDF", ".pdf") ||
            !DrawerFileCatalog.Matches("实验报告.PDF", "*.PDF") || DrawerFileCatalog.Matches("report.pdf.bak", "*.pdf"))
            throw new Exception("File-name or suffix filtering failed.");
        Console.WriteLine("PASS category/format hierarchy covers documents, pictures, media, archives, code, installers, fonts and disk images; file-name and suffix search");
        var appearance = new AdaptiveGlassAppearance();
        BitmapSource Pixel(byte value) => BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new[] { value, value, value, (byte)255 }, 4);
        appearance.Observe(Pixel(255), new Int32Rect(0, 0, 1, 1), 0, synchronize: true);
        appearance.Observe(Pixel(0), new Int32Rect(0, 0, 1, 1), .016, synchronize: true);
        if (appearance.Luminance != 0) throw new Exception("Glyph contrast lagged behind the actual new frame.");
        bool light = true;
        for (int i = 0; i < 20; i++) light = AdaptiveGlassAppearance.LightIndicator(i % 2 == 0 ? .48 : .52, light);
        if (!light) throw new Exception("Near-grey input flickered between foreground colors.");
        Console.WriteLine("PASS foreground sampling follows the current frame while hysteresis suppresses near-grey color flicker");
        return 0;
    }
}
