using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class SidebarPreviewChecks
{
    [DllImport("user32.dll")]private static extern bool SetProcessDpiAwarenessContext(nint value);
    [DllImport("dwmapi.dll")]private static extern int DwmFlush();
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private static FieldInfo F(object o,string n){for(Type? t=o.GetType();t!=null;t=t.BaseType){var f=t.GetField(n,Flags|BindingFlags.DeclaredOnly);if(f!=null)return f;}throw new Exception(n);}
    private static object Field(object o,string n)=>F(o,n).GetValue(o)!;
    private static object? Call(object o,string n,params object[] args){for(Type? t=o.GetType();t!=null;t=t.BaseType){var m=t.GetMethod(n,Flags|BindingFlags.DeclaredOnly);if(m!=null)return m.Invoke(o,args);}throw new Exception(n);}
    private static IEnumerable<T> Tree<T>(DependencyObject o)where T:DependencyObject{if(o is T t)yield return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)foreach(var c in Tree<T>(VisualTreeHelper.GetChild(o,i)))yield return c;}
    private static T Find<T>(Window w,string id)where T:DependencyObject=>Tree<T>(w).Single(x=>AutomationProperties.GetAutomationId(x)==id);
    private static void Click(Window w,string id)=>Find<Button>(w,id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    private static async Task Capture(Window w,string path){await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);await Task.Delay(100);DwmFlush();var a=w.PointToScreen(new Point());var b=w.PointToScreen(new Point(w.ActualWidth,w.ActualHeight));using var bitmap=new System.Drawing.Bitmap((int)(b.X-a.X),(int)(b.Y-a.Y));using(var graphics=System.Drawing.Graphics.FromImage(bitmap))graphics.CopyFromScreen((int)a.X,(int)a.Y,0,0,bitmap.Size);bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
    internal static int Run(string directory)
    {
        SetProcessDpiAwarenessContext(-4);Directory.CreateDirectory(directory);int result=1;var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Window? settings=null;DockWindow? dock=null;WindowTracker? tracker=null;IconService? icons=null;
        app.Startup+=async(_,_)=>{try{
            icons=new IconService();var seed=new DockSettings{Theme=DockTheme.Glass,InterfaceTheme=InterfaceTheme.Light,AutoHide=false,StartWithWindows=StartupRegistration.ReadCommand()!=null};
            for(int i=0;i<7;i++)seed.Pins.Add(new PinnedItem{Name="文件夹 "+i,Target=Environment.GetFolderPath(Environment.SpecialFolder.Windows),Kind=ItemKind.Folder});
            var store=new SettingsService(Path.Combine(directory,"data"));var model=new DockViewModel(seed,store,icons);await model.LoadIconsAsync();tracker=new WindowTracker(app.Dispatcher);dock=new DockWindow(model,tracker);
            var type=typeof(DockSurface).Assembly.GetType("DockForWindows.Views.SettingsWindow")!;var palette=Activator.CreateInstance(typeof(DockSurface).Assembly.GetType("DockForWindows.Views.Palette")!,new object[]{seed})!;
            settings=(Window)Activator.CreateInstance(type,new object[]{dock,palette,seed,0})!;F(dock,"_settings").SetValue(dock,settings);((CheckBox)Field(settings,"_live")).IsChecked=false;
            settings.Topmost=true;settings.Show();await Task.Delay(600);
            var sidebar=(Grid)Field(settings,"_sidebar");var draft=(DockSettings)Field(settings,"_draft");
            Check(sidebar.IsVisible&&sidebar.ActualWidth>150,"left sidebar shows four categories");
            Check(Find<Button>(settings,"settings-shell-back").TranslatePoint(new Point(),settings).X>=sidebar.ActualWidth,"back and forward sit in the content toolbar");
            Check(Find<CheckBox>(settings,"live-preview").IsVisible&&!Tree<FrameworkElement>(settings).Any(x=>AutomationProperties.GetAutomationId(x)=="appearance-stage"),"dock uses a desktop live toggle instead of wallpaper");
            Check(Tree<Button>(settings).Any(x=>AutomationProperties.GetAutomationId(x)=="advanced-icons"),"advanced settings links are inline on the dock page");
            var controls=(StackPanel)Find<Button>(settings,"settings-shell-window-close").Parent;
            Check(controls.Children.OfType<Button>().Select(x=>AutomationProperties.GetAutomationId(x)).SequenceEqual(new[]{"settings-shell-window-minimize","settings-shell-window-maximize","settings-shell-window-close"}),"traffic lights are yellow, green, red");
            Check(Find<Button>(settings,"save-settings").IsVisible&&Find<Button>(settings,"cancel-settings").IsVisible&&Find<Button>(settings,"save-settings").TranslatePoint(new Point(),settings).X<Find<Button>(settings,"settings-shell-window-minimize").TranslatePoint(new Point(),settings).X,"save and cancel are visible before the traffic lights");
            var theme=(ComboBox)Field(settings,"_theme");var material=(ListBox)Field(settings,"_material");theme.SelectedIndex=(int)DockTheme.Dark;await Task.Delay(90);Check(material.SelectedIndex==2,"detailed theme changes refresh the quick inspector immediately");material.SelectedIndex=1;await Task.Delay(90);Check(draft.Theme==DockTheme.Light&&theme.SelectedIndex==(int)DockTheme.Light,"quick and detailed theme controls share the same draft");theme.SelectedIndex=(int)DockTheme.Glass;
            var light=Find<Button>(settings,"settings-shell-window-close");light.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=System.Windows.Input.Mouse.MouseEnterEvent});await Task.Delay(150);Check(((ScaleTransform)light.RenderTransform).ScaleX>1.08,"traffic light gently grows on hover");light.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=System.Windows.Input.Mouse.MouseLeaveEvent});
            await Capture(settings,Path.Combine(directory,"01-dock.png"));Click(settings,"settings-sidebar-toggle");await Task.Delay(500);
            var toggle=Find<Button>(settings,"settings-sidebar-toggle");double toggleCenter=toggle.TranslatePoint(new Point(toggle.ActualWidth/2,0),settings).X;
            var sidebarIcons=Tree<FrameworkElement>(sidebar).Where(x=>x.GetType().Name=="ControlCenterIcon").ToArray();Check(sidebarIcons.Length==4&&sidebarIcons.All(x=>Math.Abs(x.TranslatePoint(new Point(x.ActualWidth/2,0),settings).X-toggleCenter)<1),"collapsed icons align vertically with the sidebar toggle");await Capture(settings,Path.Combine(directory,"02-collapsed.png"));Click(settings,"settings-sidebar-toggle");
            Click(settings,"settings-tab-control-center");await Task.Delay(500);Check(Find<CheckBox>(settings,"control-live-preview").IsVisible&&!Tree<FrameworkElement>(settings).Any(x=>AutomationProperties.GetAutomationId(x)=="control-center-layout-preview"),"control center has its live toggle at the top and no wallpaper preview");await Capture(settings,Path.Combine(directory,"03-control-center.png"));
            Click(settings,"settings-shell-back");await Task.Delay(500);Check(Find<CheckBox>(settings,"live-preview").IsVisible,"back returns to dock");Click(settings,"settings-shell-forward");await Task.Delay(500);Check(Find<CheckBox>(settings,"control-live-preview").IsVisible,"forward restores control center");
            Click(settings,"settings-tab-general");await Task.Delay(500);Click(settings,"general-accent-B65980");await Task.Delay(200);Check(draft.InterfaceAccent=="#B65980"&&((SolidColorBrush)settings.Resources["SettingsAccent"]).Color==Color.FromRgb(182,89,128),"theme preset updates global accent resources");var startupSwitch=Find<CheckBox>(settings,"general-startup");var track=(Border)startupSwitch.Template.FindName("SwitchTrack",startupSwitch);Check(((SolidColorBrush)track.Background).Color==((SolidColorBrush)settings.Resources["SettingsAccent"]).Color,"checked switches follow theme changes immediately");
            var copy=draft.Copy();var applied=new DockSettings();applied.ApplyPreferences(copy);var loaded=System.Text.Json.JsonSerializer.Deserialize<DockSettings>(System.Text.Json.JsonSerializer.Serialize(applied))!;loaded.Normalize();Check(loaded.InterfaceAccent==draft.InterfaceAccent,"theme preset survives copy, apply and JSON roundtrip");loaded.InterfaceAccent="invalid";loaded.Normalize();Check(loaded.InterfaceAccent==SettingsAccentPresets.Default,"invalid accent falls back safely");await Capture(settings,Path.Combine(directory,"04-general.png"));
            settings.WindowState=WindowState.Minimized;await Task.Delay(100);Check(!settings.IsVisible,"native minimize hides settings");dock.OpenSettings();await Task.Delay(100);Check(settings.IsVisible&&settings.WindowState==WindowState.Normal&&ReferenceEquals(Field(dock,"_settings"),settings),"tray open restores the same settings instance");settings.Close();dock.OpenSettings();await Task.Delay(400);Console.WriteLine("INFO restored bounds: "+settings.Left+","+settings.Top+"; screen="+settings.PointToScreen(new Point()));Check(settings.IsVisible&&ReferenceEquals(Field(settings,"_draft"),draft),"tray restore preserves the draft");
            draft.Animations=true;double committed=model.Settings.IconSize;draft.IconSize=committed+4;Call(settings,"QueuePreview");await Task.Delay(850);Check(model.Settings.IconSize==committed,"editing does not automatically commit the draft");
            Click(settings,"save-settings");await Task.Delay(150);double saved=model.Settings.IconSize;Check(saved==committed+4&&store.Load().IconSize==saved,"Save commits through the settings persistence chain");
            draft.IconSize=saved+4;Call(settings,"QueuePreview");await Task.Delay(150);Click(settings,"cancel-settings");settings=(Window)Field(dock,"_settings");await Task.Delay(400);Check(model.Settings.IconSize==saved&&((DockSettings)Field(settings,"_draft")).IconSize==saved&&store.Load().IconSize==saved,"Cancel restores the last saved settings without writing the discarded draft");
            result=0;
        }catch(Exception ex){Console.Error.WriteLine(ex);}finally{if(settings!=null)Call(settings,"ClosePermanently");dock?.Close();tracker?.Dispose();icons?.Dispose();app.Shutdown(result);}};app.Run();return result;
    }
}
