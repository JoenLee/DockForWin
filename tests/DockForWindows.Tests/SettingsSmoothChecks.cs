using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using DockForWindows.Views;

internal static class SettingsSmoothChecks
{
    private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    private static object Field(object o,string name){for(var t=o.GetType();t is not null;t=t.BaseType)if(t.GetField(name,F|BindingFlags.DeclaredOnly) is {} f)return f.GetValue(o)!;throw new MissingFieldException(name);}
    private static IEnumerable<T> Tree<T>(DependencyObject o)where T:DependencyObject{if(o is T t)yield return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)foreach(var c in Tree<T>(VisualTreeHelper.GetChild(o,i)))yield return c;}
    private static void Check(bool valid,string message){if(!valid)throw new Exception(message);Console.WriteLine("PASS "+message);}
    private static void Call(object o,string method)=>o.GetType().GetMethod(method,F)!.Invoke(o,null);
    internal static int VerifyScrollAxes()
    {
        try{
            var viewer=new ScrollViewer{Width=120,Height=120,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=new Border{Width=1000,Height=1000}};
            viewer.Measure(new Size(120,120));viewer.Arrange(new Rect(0,0,120,120));viewer.UpdateLayout();
            var shift=new TranslateTransform();var motion=new ListScrollMotion(viewer,shift);
            motion.Scroll(-120);for(int i=0;i<12;i++){motion.Step(1d/60);viewer.UpdateLayout();}
            Check(viewer.VerticalOffset>0&&viewer.HorizontalOffset==0,"drawer scroll engine retains vertical movement");motion.Stop();viewer.ScrollToTop();viewer.UpdateLayout();
            motion.Horizontal=true;motion.Scroll(-120);for(int i=0;i<12;i++){motion.Step(1d/60);viewer.UpdateLayout();}
            Check(viewer.HorizontalOffset>0&&viewer.VerticalOffset==0,"Dock uses the same engine along the horizontal axis");motion.Stop();
            Check(shift.X==0&&shift.Y==0&&!(bool)Field(motion,"_moving"),"stopping clears both axes and releases the rendering subscription");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
    private static void Capture(Window w,string path){w.UpdateLayout();var a=w.PointToScreen(new Point());var b=w.PointToScreen(new Point(w.ActualWidth,w.ActualHeight));using var bitmap=new System.Drawing.Bitmap((int)(b.X-a.X),(int)(b.Y-a.Y));using(var graphics=System.Drawing.Graphics.FromImage(bitmap))graphics.CopyFromScreen((int)a.X,(int)a.Y,0,0,bitmap.Size);bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);}
    internal static int Run(string directory,bool verify,bool runtime=false)
    {
        Directory.CreateDirectory(directory);int result=1;var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        DockWindow? dock=null;SettingsWindow? window=null;WindowTracker? tracker=null;IconService? icons=null;
        app.Startup+=async(_,_)=>{
            var metrics=new Dictionary<string,double>();var gaps=new List<double>();var clock=Stopwatch.StartNew();double last=clock.Elapsed.TotalMilliseconds;
            var operations=new Dictionary<DispatcherOperation,double>();
            app.Dispatcher.Hooks.OperationStarted+=(_,e)=>operations[e.Operation]=clock.Elapsed.TotalMilliseconds;
            app.Dispatcher.Hooks.OperationCompleted+=(_,e)=>{if(operations.Remove(e.Operation,out double start)&&clock.Elapsed.TotalMilliseconds-start>80){var method=e.Operation.GetType().GetField("_method",F)?.GetValue(e.Operation) as Delegate;Console.WriteLine($"SLOW dispatcher {clock.Elapsed.TotalMilliseconds-start:F1} ms: {method?.Method}, priority={e.Operation.Priority}");}};
            var probe=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};probe.Tick+=(_,_)=>{double now=clock.Elapsed.TotalMilliseconds;gaps.Add(now-last);last=now;};probe.Start();
            try{
                icons=new IconService();var seed=new DockSettings{Theme=DockTheme.Glass,InterfaceTheme=InterfaceTheme.Light,Animations=true,StartWithWindows=StartupRegistration.ReadCommand()!=null};
                var model=new DockViewModel(seed,new SettingsService(Path.Combine(directory,"isolated-data")),icons);tracker=new WindowTracker(app.Dispatcher);dock=new DockWindow(model,tracker);if(runtime){dock.Show();await Task.Delay(350);}
                gaps.Clear();last=clock.Elapsed.TotalMilliseconds;var timer=Stopwatch.StartNew();window=new SettingsWindow(dock,new Palette(seed));metrics["construct_ms"]=timer.Elapsed.TotalMilliseconds;
                if(!runtime)((CheckBox)Field(window,"_live")).IsChecked=false;window.Topmost=true;window.Show();await Task.Delay(1200);metrics["opening_max_input_gap_ms"]=gaps.DefaultIfEmpty(0).Max();metrics["dock_layered"]=dock.AllowsTransparency?1:0;metrics["render_tier"]=RenderCapability.Tier>>16;var display=new FramePerformance();display.Detect(new System.Windows.Interop.WindowInteropHelper(window).Handle);metrics["display_refresh_hz"]=display.RefreshRate;
                var host=(SettingsPageHost)Field(window,"_pages");var switches=new List<double>();gaps.Clear();
                foreach(string route in new[]{"control-center","general","appearance"}){timer.Restart();host.Navigate(route);window.UpdateLayout();switches.Add(timer.Elapsed.TotalMilliseconds);await Task.Delay(450);}
                metrics["other_switch_max_ms"]=switches.Take(3).Max();metrics["switching_max_input_gap_ms"]=gaps.DefaultIfEmpty(0).Max();
                timer.Restart();gaps.Clear();last=clock.Elapsed.TotalMilliseconds;double maxSet=0,maxStep=0;
                for(int i=0;i<30;i++){var step=Stopwatch.StartNew();window.Left+=i%2==0?2:-2;maxSet=Math.Max(maxSet,step.Elapsed.TotalMilliseconds);await Task.Delay(16);maxStep=Math.Max(maxStep,step.Elapsed.TotalMilliseconds);}
                metrics["moving_max_input_gap_ms"]=gaps.DefaultIfEmpty(0).Max();metrics["moving_max_set_ms"]=maxSet;metrics["moving_max_step_ms"]=maxStep;
                foreach(var pair in metrics)Console.WriteLine($"{pair.Key}: {pair.Value:F2}");File.WriteAllText(Path.Combine(directory,"timing.json"),JsonSerializer.Serialize(metrics,new JsonSerializerOptions{WriteIndented=true}));
                if(verify)await Verify(window,host,directory);
                result=0;
            }catch(Exception ex){Console.Error.WriteLine(ex);}finally{probe.Stop();window?.ClosePermanently();dock?.Close();tracker?.Dispose();icons?.Dispose();app.Shutdown(result);}
        };app.Run();return result;
    }
    private static async Task Verify(SettingsWindow window,SettingsPageHost host,string directory)
    {
        Console.WriteLine("界面与滚动检查");host.Navigate("appearance");await Task.Delay(300);window.UpdateLayout();
        var pages=(Dictionary<string,ScrollViewer>)Field(window,"_settingsPages");var page=pages["appearance"];
        Check(!Tree<TextBlock>(page).Any(t=>t.Text=="固定项目"),"requested pinned-project card is removed");
        foreach(var rows in Tree<StackPanel>(page))if(rows.Children.Count>0&&rows.Children[0] is Border border)Check(border.Height!=1,"no orphan separator at the beginning of a settings group");
        Check(((FrameworkElement)page.Content).CacheMode is null&&page.CacheMode is null,"scrolling does not cache the entire long page");
        page.ApplyTemplate();var presenter=(ScrollContentPresenter)page.Template.FindName("PART_ScrollContentPresenter",page);
        Check(presenter.OpacityMask is LinearGradientBrush mask&&mask.GradientStops[0].Color.A==0&&mask.GradientStops[^1].Color.A==0,"settings viewport fades at both ends");
        var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=page};page.RaiseEvent(wheel);await Task.Delay(200);
        Check(wheel.Handled&&page.VerticalOffset>0,"wheel uses the shared inertial scroll engine");
        Check(((FrameworkElement)page.Content).CacheMode is null&&((FrameworkElement)page.Content).IsHitTestVisible,"scrolling preserves control hit testing without a large texture cache");
        var nav=Tree<GlassButtonChrome>(window).Single(c=>AutomationProperties.GetAutomationId(c)=="settings-navigation-capsule");
        Check(Tree<Button>(nav).Count()==2&&Tree<Border>(nav).Any(b=>b.Width==1&&b.Height==14),"history controls share one glass capsule with a divider");
        var sidebar=Tree<Button>(window).Single(b=>AutomationProperties.GetAutomationId(b)=="settings-sidebar-toggle");var save=(Button)Field(window,"_save");
        Check(Tree<GlassButtonChrome>(sidebar).Any(c=>c.SideDarkness<=.06)&&Tree<GlassButtonChrome>(save).Any(c=>c.SideDarkness<=.06),"sidebar and save use low-darkness glass");
        sidebar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});await Task.Delay(180);
        Check(sidebar.RenderTransform is ScaleTransform scale&&scale.ScaleX>1&&sidebar.RenderTransformOrigin==new Point(.5,.5),"glass control magnifies about its center on hover");
        sidebar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseLeaveEvent});
        Call(window,"ShowSaveSuccess");await Task.Delay(180);
        Check(Tree<GlassButtonChrome>(save).Single().SurfaceBrush is SolidColorBrush tint&&tint.Color.G>tint.Color.R&&((FrameworkElement)save.Content).ActualWidth>0,"save confirmation reaches the rendered chrome and glyph");
        Check(save.Content is System.Windows.Shapes.Path tick&&tick.Stroke==Brushes.White&&save.Background is SolidColorBrush green&&green.Color.G>green.Color.R,"successful save shows a green capsule and white tick");
        Check(!Tree<TextBlock>(window).Any(t=>t.Text=="设置已保存"),"save confirmation adds no footer message");Capture(window,Path.Combine(directory,"saved-and-fades.png"));Call(window,"ResetSaveFeedback");
        Check(save.Content is string,"editing restores the save label");
        host.Navigate("control-center");await Task.Delay(200);window.UpdateLayout();
        Check(Tree<StackPanel>(pages["control-center"]).Any(p=>p.Margin.Left==38&&p.Children.Count==0),"collapsed module editors are not constructed eagerly");
        var more=Tree<Button>(pages["control-center"]).First(b=>AutomationProperties.GetName(b).StartsWith("自定义 "));
        more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
        Check(Tree<StackPanel>(pages["control-center"]).Any(p=>p.Margin.Left==38&&p.Visibility==Visibility.Visible&&p.Children.Count>0),"module customization is constructed on first disclosure");
        host.Navigate("general");await Task.Delay(400);Check(host.CurrentKey=="general","General opens without a widget gallery");
    }
}
