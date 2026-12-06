using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class DrawerSelectionChecks
{
    private static object Field(object owner, string name) => owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    private static object? Call(object owner, string name, params object[] args) => owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, args);
    private static void Check(bool valid, string message) { if (!valid) throw new Exception(message); Console.WriteLine("PASS " + message); }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        string[] paths = Enumerable.Range(0, 6).Select(i => Path.Combine(directory, "selection-" + i + ".txt")).ToArray();
        foreach (string path in paths) File.WriteAllText(path, "Isolated selection fixture.");
        File.WriteAllText(Path.Combine(directory, "desktop-drawer.json"), JsonSerializer.Serialize(new {
            Initialized = true, Paths = paths, OriginalAttributes = paths.ToDictionary(path => path, _ => 0), Width = 440, Height = 720 }));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var icons = new IconService(); DockWindow? dock = null; DesktopDrawerWindow? drawer = null; int result = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                var settings = new DockSettings { Theme = DockTheme.Custom, AutoHide = false, HideOnDesktop = false,
                    HideWhenFullscreen = false, Animations = false, ShowRunningApps = false, ShowRecentApps = false };
                var model = new DockViewModel(settings, new SettingsService(Path.Combine(directory, "dock-data")), icons);
                dock = new DockWindow(model, new WindowTracker(app.Dispatcher)); dock.Show(); await Task.Delay(250);
                foreach (string name in new[] { "_edgeTimer", "_glassTimer", "_hideDelay" }) ((DispatcherTimer)Field(dock, name)).Stop();
                drawer = new DesktopDrawerWindow(dock, (FrameworkElement)Field(dock, "_drawerOrbButton"), directory, icons);
                drawer.Show(); Call(drawer, "Reveal"); await Task.Delay(650); drawer.UpdateLayout();
                var selection = (HashSet<string>)Field(drawer, "_selection");
                var tiles = (Dictionary<string, StackPanel>)Field(drawer, "_tiles");
                var panel = (FrameworkElement)Field(drawer, "_panel"); var viewport = (ScrollViewer)Field(drawer, "_fileViewport");
                void PressTile(StackPanel tile) => tile.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseDownEvent });
                PressTile(tiles[paths[0]]);
                Check(ReferenceEquals(Field(drawer, "_pressedTile"), tiles[paths[0]]) && Mouse.Captured == viewport,
                    "tile press routes through the viewport and captures its drag gesture");
                Mouse.Capture(null);
                Check(Field(drawer, "_pressedTile") is null, "lost capture clears the pressed tile instead of leaving a stale drag");
                PressTile(tiles[paths[0]]); Call(drawer, "Reload"); drawer.UpdateLayout();
                Check(Field(drawer, "_pressedTile") is null && Mouse.Captured is null,
                    "reload during a gesture releases capture and the removed tile");
                selection.Clear();
                Call(drawer, "SelectTile", paths[0], true); Call(drawer, "SelectTile", paths[1], true);
                Check(selection.SetEquals(paths.Take(2)), "Ctrl selection adds independent items");
                Call(drawer, "SelectTile", paths[1], true);
                Check(selection.SetEquals(paths.Take(1)), "Ctrl selection toggles an already selected item off");
                Call(drawer, "SelectTile", paths[1], true); Call(drawer, "SelectTile", paths[0], false);
                Check(selection.SetEquals(paths.Take(2)), "pressing an existing selected item preserves the group for dragging");
                Rect Bounds(int index) => tiles[paths[index]].TransformToAncestor(panel).TransformBounds(new Rect(tiles[paths[index]].RenderSize));
                var first = Bounds(0); var second = Bounds(1);
                var start = new Point(first.Left - 1, first.Top - 1);
                Call(drawer, "BeginMarqueeSelection", start, false);
                Call(drawer, "UpdateMarqueeSelection", new Point(second.Right - 1, second.Bottom - 1));
                Check(selection.SetEquals(paths.Take(2)), "marquee selects intersecting rendered tiles without selecting neighbours");
                Call(drawer, "FinishMarquee");
                selection.Clear(); Call(drawer, "SelectTile", paths[5], true);
                Call(drawer, "BeginMarqueeSelection", start, true);
                Call(drawer, "UpdateMarqueeSelection", new Point(second.Right - 1, second.Bottom - 1));
                Check(selection.SetEquals(new[] { paths[0], paths[1], paths[5] }), "Ctrl marquee keeps the pre-existing selection");
                Call(drawer, "UpdateMarqueeSelection", new Point(first.Right - 1, first.Bottom - 1));
                Check(selection.SetEquals(new[] { paths[0], paths[5] }), "shrinking an additive marquee removes items outside its current bounds");
                Call(drawer, "FinishMarquee");
                var blank = new Point(viewport.ActualWidth - 10, viewport.ActualHeight - 15);
                Check(viewport.InputHitTest(blank) is not null, "empty viewport space receives mouse input for starting a marquee");
                Call(drawer, "BeginMarqueeSelection", viewport.TranslatePoint(blank, panel), false); Call(drawer, "FinishMarquee");
                Check(selection.Count == 0 && tiles.Values.All(tile => ((SolidColorBrush)tile.Background).Color.A == 0),
                    "clicking blank space clears both selection and visible highlights");
                Call(drawer, "SelectTile", paths[2], true); Call(drawer, "Reload"); drawer.UpdateLayout();
                Check(selection.Contains(paths[2]) && ((SolidColorBrush)tiles[paths[2]].Background).Color.A > 0,
                    "reload preserves selected items and their highlights");
                Call(drawer, "BeginMarqueeSelection", start, false); Mouse.Capture(viewport); Mouse.Capture(null);
                Check(!(bool)Field(drawer, "_selecting") && ((UIElement)Field(drawer, "_marquee")).Visibility == Visibility.Collapsed,
                    "lost mouse capture ends marquee selection and removes its rectangle");
                var search = (TextBox)Field(drawer, "_fileSearch");
                search.Text = "selection-2"; drawer.UpdateLayout();
                Check(tiles.Count == 1 && tiles.ContainsKey(paths[2]) && selection.Count == 0, "file-name search filters visible items and clears the old selection");
                search.Text = "*.TXT"; drawer.UpdateLayout();
                Check(tiles.Count == paths.Length, "extension search is case-insensitive and supports the wildcard suffix");
                search.Text = "no-matching-name"; drawer.UpdateLayout();
                Check(tiles.Count == 0, "an empty search result does not retain stale tiles");
                search.Clear(); drawer.UpdateLayout();
                Check(tiles.Count == paths.Length, "clearing search restores all collected files");
                var items = (StackPanel)Field(drawer, "_items");
                var category = (StackPanel)items.Children[0]; var format = (StackPanel)category.Children[1];
                Check(((TextBlock)category.Children[0]).Text == "文档" && ((TextBlock)format.Children[0]).Text == "TXT",
                    "drawer renders category headers with nested format headers");
                result = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { drawer?.Close(); dock?.Close(); app.Shutdown(result); }
        };
        try { app.Run(); return result; }
        finally { foreach (string path in paths) if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } }
    }
}
