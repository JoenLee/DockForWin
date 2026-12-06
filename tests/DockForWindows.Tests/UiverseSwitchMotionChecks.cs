using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DockForWindows.Views;
internal static class UiverseSwitchMotionChecks
{
 static int count;static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
 internal static int Run(){var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;var box=new CheckBox{Content="Switch",IsChecked=false};var window=new Window{Width=300,Height=120,Content=box};window.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/DockForWindows;component/Views/SettingsShellStyles.xaml",UriKind.Relative)});window.Resources["SettingsAccent"]=Brushes.Black;window.Resources["SettingsSwitchOff"]=Brushes.LightGray;
 window.Loaded+=async(_,_)=>{try{await Task.Delay(70);
 var type=typeof(SettingsSwitchMotion);var flags=BindingFlags.Static|BindingFlags.NonPublic;var curve=(KeySpline)type.GetField("SwitchEaseOut",flags)!.GetValue(null)!;Check((double)type.GetField("SwitchSeconds",flags)!.GetRawConstantValue()! == .2,"duration equals the supplied CSS 200ms");Check(curve.ControlPoint1==new Point(0,0)&&curve.ControlPoint2==new Point(.58,1)&&Math.Abs(curve.GetSplineProgress(.5)-.684643)<.002,"curve is CSS ease-out, without spring overshoot");
 var knob=(Border)box.Template.FindName("SwitchKnob",box);var track=(Border)box.Template.FindName("SwitchTrack",box);var transforms=(TransformGroup)knob.RenderTransform;var scale=(ScaleTransform)transforms.Children[0];var shift=(TranslateTransform)transforms.Children[1];double width=knob.Width,height=knob.Height,travel=track.Width-knob.Width-2*knob.Margin.Left;
 var startColor=((SolidColorBrush)track.Background).Color;box.IsChecked=true;Check(box.IsChecked==true,"logical state responds immediately");await Task.Delay(80);double position=shift.X;var color=((SolidColorBrush)track.Background).Color;Check(position>=0&&position<=travel,"thumb stays inside its existing track");double progress=position/travel;Check(Math.Abs(color.ScR-startColor.ScR*(1-progress))<.04,"track tint and thumb movement share the same easing timeline");await Task.Delay(220);Check(Math.Abs(shift.X-travel)<.001&&((SolidColorBrush)track.Background).Color==Colors.Black,"on state settles at the original geometry and color");
 box.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent});await Task.Delay(40);Check(scale.ScaleX==1&&scale.ScaleY==1,"press does not stretch the knob");box.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonUpEvent});
 for(int i=0;i<16;i++){double before=shift.X;box.IsChecked=!(box.IsChecked==true);Check(Math.Abs(shift.X-before)<.01,"rapid reversal starts at the current position: "+i);await Task.Delay(16);Check(shift.X>=-.001&&shift.X<=travel+.001,"rapid reversal never overshoots: "+i);}
 box.IsChecked=false;await Task.Delay(260);Check(Math.Abs(shift.X)<.001&&((SolidColorBrush)track.Background).Color==Colors.LightGray,"off state settles at its existing endpoint");Check(knob.Width==width&&knob.Height==height&&scale.ScaleX==1,"switch appearance is unchanged");window.Close();await Task.Delay(50);Check(!shift.HasAnimatedProperties&&!((SolidColorBrush)track.Background).HasAnimatedProperties,"unload releases animation clocks");Console.WriteLine("Passed "+count+" switch motion checks");result=0;
 }catch(Exception ex){Console.Error.WriteLine(ex);}finally{window.Close();app.Shutdown(result);}};app.Run(window);return result;}
}
