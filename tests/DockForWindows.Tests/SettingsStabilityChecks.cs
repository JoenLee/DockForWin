using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class SettingsStabilityChecks
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    static object Field(object o,string key){for(Type? t=o.GetType();t!=null;t=t.BaseType)if(t.GetField(key,Flags) is FieldInfo f)return f.GetValue(o)!;throw new Exception(key);}
    static IEnumerable<T> Tree<T>(DependencyObject o)where T:DependencyObject{if(o is T t)yield return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)foreach(var c in Tree<T>(VisualTreeHelper.GetChild(o,i)))yield return c;}
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static void Capture(FrameworkElement target,string path){var bmp=new RenderTargetBitmap((int)Math.Ceiling(target.ActualWidth),(int)Math.Ceiling(target.ActualHeight),96,96,PixelFormats.Pbgra32);bmp.Render(target);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var file=File.Create(path);encoder.Save(file);}
    internal static int Run(string directory,bool english=false)
    {
        Directory.CreateDirectory(directory);UiText.SetLanguage(english?"en-US":"zh-CN");int result=1;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async(_,_)=>{using var icons=new IconService();using var tracker=new WindowTracker(app.Dispatcher);SettingsWindow? settings=null;DockWindow? dock=null;
            try{
                var seed=new DockSettings{Language=english?"en-US":"zh-CN",InterfaceTheme=InterfaceTheme.Light,StartWithWindows=StartupRegistration.ReadCommand()!=null};
                var store=new SettingsService(Path.Combine(directory,"profile"));var model=new DockViewModel(seed,store,icons);dock=new DockWindow(model,tracker);
                settings=new SettingsWindow(dock,new Palette(seed),seed,0);((CheckBox)Field(settings,"_live")).IsChecked=false;settings.Show();await Task.Delay(600);
                var host=(SettingsPageHost)Field(settings,"_pages");var sizes=new List<object>();
                foreach(var key in new[]{"appearance","general","interface","icons","motion","apps","placement","system","performance","about"}){
                    host.Navigate(key);await Task.Delay(260);settings.UpdateLayout();
                    var scroll=host.Children.OfType<ScrollViewer>().FirstOrDefault(s=>s.IsVisible);
                    sizes.Add(new{Key=key,Width=settings.ActualWidth,Height=settings.ActualHeight,Extent=scroll?.ExtentHeight,Viewport=scroll?.ViewportHeight,Scrollable=scroll?.ScrollableHeight});
                    if(key=="icons")Capture(settings,Path.Combine(directory,"icons.png"));
                    if(key!="appearance" && settings.ActualHeight>=600)Check(scroll is {ScrollableHeight:0,ComputedVerticalScrollBarVisibility:Visibility.Collapsed},"short page fits without scrolling: "+key+" ("+scroll?.ExtentHeight+" / "+scroll?.ViewportHeight+")");
                    if(key is "general" or "appearance" or "icons")Capture(settings,Path.Combine(directory,key+".png"));
                }
                File.WriteAllText(Path.Combine(directory,"page-sizes.json"),JsonSerializer.Serialize(sizes,new JsonSerializerOptions{WriteIndented=true}));
                host.Navigate("appearance");await Task.Delay(250);var longPage=host.Children.OfType<ScrollViewer>().Single(s=>s.IsVisible);
                Check(longPage.ScrollableHeight>100,"real overflow still scrolls");Check(!Tree<TextBlock>(longPage).Any(t=>t.Text==UiText.Get("高级设置")) && Tree<TextBlock>(longPage).Any(t=>t.Text==UiText.Get("精细调节")),"advanced heading is not duplicated");
                longPage.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=UIElement.PreviewMouseWheelEvent});
                Check(((FrameworkElement)longPage.Content).CacheMode is BitmapCache,"inertial scroll caches the static body instead of repainting all shadows");
                await Task.Delay(900);Check(longPage.VerticalOffset>0 && ((FrameworkElement)longPage.Content).CacheMode==null,"scroll moves and releases its temporary cache");
                var shell=(Grid)Field(settings,"_shellContent");
                foreach(var state in new[]{WindowState.Maximized,WindowState.Normal}){settings.WindowState=state;await Task.Delay(200);settings.HideToTray();settings.RestoreFromTray();await Task.Delay(200);var geometry=(RectangleGeometry)((GeometryDrawing)((DrawingBrush)shell.OpacityMask).Drawing).Geometry;Check(geometry.RadiusX==(state==WindowState.Maximized?0:12),"outer radius survives hide/restore: "+state);}
                Check(shell.Clip is RectangleGeometry {RadiusX:12} && ReferenceEquals(((GeometryDrawing)((DrawingBrush)shell.OpacityMask).Drawing).Geometry,shell.Clip),"outer clip and antialias mask share the restored outline");
                settings.Height=520;host.Navigate("general");await Task.Delay(200);Check(host.Children.OfType<ScrollViewer>().Single(s=>s.IsVisible).ScrollableHeight>0,"smaller windows retain access to overflowing settings");
                Capture(settings,Path.Combine(directory,"restored.png"));result=0;
            }catch(Exception e){Console.WriteLine(e);File.WriteAllText(Path.Combine(directory,"exception.txt"),e.ToString());}
            finally{settings?.ClosePermanently();dock?.Close();app.Shutdown(result);}
        };app.Run();return result;
    }
}
