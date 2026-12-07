using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class MenuHierarchyChecks
{
    private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    private static object Field(object o,string name){for(var t=o.GetType();t is not null;t=t.BaseType)if(t.GetField(name,F|BindingFlags.DeclaredOnly) is FieldInfo field)return field.GetValue(o)!;throw new MissingFieldException(name);}
    private static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{if(root is T value)yield return value;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    private static T Find<T>(DependencyObject root,string id)where T:DependencyObject=>Tree<T>(root).Single(c=>AutomationProperties.GetAutomationId(c)==id);
    private static void Capture(Window window,string path){window.UpdateLayout();var dpi=VisualTreeHelper.GetDpi(window);var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth*dpi.DpiScaleX),(int)Math.Ceiling(window.ActualHeight*dpi.DpiScaleY),96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);int result=1;var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        DockWindow? dock=null;SettingsWindow? window=null;WindowTracker? tracker=null;IconService? icons=null;
        app.Startup+=async(_,_)=>{
            try{
                icons=new IconService();var seed=new DockSettings{Theme=DockTheme.Glass,Animations=true,InterfaceTheme=InterfaceTheme.Light};
                var model=new DockViewModel(seed,new SettingsService(Path.Combine(directory,"isolated-data")),icons);tracker=new WindowTracker(app.Dispatcher);dock=new DockWindow(model,tracker);
                window=new SettingsWindow(dock,new Palette(seed));((CheckBox)Field(window,"_live")).IsChecked=false;window.Show();await Task.Delay(700);
                var host=(SettingsPageHost)Field(window,"_pages");var pages=(Dictionary<string,ScrollViewer>)Field(window,"_settingsPages");
                var ranges=(Dictionary<string,Slider>)Field(window,"_ranges");var colors=(Dictionary<string,TextBox>)Field(window,"_colors");var draft=(DockSettings)Field(window,"_draft");
                foreach(var route in new[]{"appearance","control-center","general"}){
                    host.Navigate(route);await Task.Delay(350);window.UpdateLayout();
                    Check(Tree<Slider>(pages[route]).Any()||Tree<CheckBox>(pages[route]).Any(),route+" exposes its adjustment parameters directly");
                    Check(!Tree<Button>(pages[route]).Any(b=>AutomationProperties.GetAutomationId(b).StartsWith("advanced-")||AutomationProperties.GetAutomationId(b).StartsWith("settings-section-")),route+" has no extra navigation layer for parameters");
                    Capture(window,Path.Combine(directory,route+".png"));
                }
                foreach(string id in ranges.Keys.Concat(colors.Keys).Concat(new[]{"reset-theme","animations","hide-taskbar-apps","start-with-windows","interface-theme","general-language"})){
                    Check(window.ShowSetting(id),"parameter retains a route: "+id);
                    window.UpdateLayout();
                    Check(Tree<FrameworkElement>(pages[host.CurrentKey]).Any(c=>AutomationProperties.GetAutomationId(c)==id||(colors.TryGetValue(id,out var color)&&ReferenceEquals(c,color))),"route owns its parameter: "+id);
                }
                Check(!Tree<CheckBox>(pages["appearance"]).Any(c=>AutomationProperties.GetAutomationId(c)=="animations")&&Tree<CheckBox>(pages["general"]).Count()==3,"global animation and taskbar integration have a single owner in General");
                window.ShowSetting("control-material-override");await Task.Delay(300);var toggle=Find<CheckBox>(pages[host.CurrentKey],"control-material-override");var material=Find<StackPanel>(pages[host.CurrentKey],"control-material-parameters");
                toggle.IsChecked=false;Check(material.Visibility==Visibility.Collapsed,"inherited Control Center parameters are collapsed");toggle.IsChecked=true;Check(material.Visibility==Visibility.Visible,"independent Control Center parameters expand");
                double before=seed.GlassFrost;ranges["glass-frost"].Value=37;Check(Math.Abs(draft.GlassFrost-.37)<.001&&seed.GlassFrost==before,"editing still changes only the draft");
                window.ShowSetting("glass-frost");await Task.Delay(300);string detail=host.CurrentKey;host.Back();host.Forward();Check(host.CurrentKey==detail&&ranges["glass-frost"].Value==37,"back/forward retains values and exact source page");
                colors["background-color"].Text="invalid";Check(!((Button)Field(window,"_save")).IsEnabled,"invalid color still blocks saving");colors["background-color"].Text="#123456";Check(((Button)Field(window,"_save")).IsEnabled,"valid color restores saving");
                Check(!Tree<Button>(window).Any(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="settings-tab-introduce"),"Introduce entry is removed");
                Check(seed.Animations&&seed.GlassFrost==before,"navigation and edits never commit the live configuration");result=0;
            }catch(Exception ex){Console.Error.WriteLine(ex);}finally{window?.ClosePermanently();dock?.Close();tracker?.Dispose();icons?.Dispose();app.Shutdown(result);}
        };app.Run();return result;
    }
}
