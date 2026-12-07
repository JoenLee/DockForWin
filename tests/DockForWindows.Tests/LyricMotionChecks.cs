using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using DockForWindows.Services;
using DockForWindows.Views;

internal static class LyricMotionChecks
{
    private static int _count;
    private static void Check(bool ok,string label){if(!ok)throw new Exception(label);_count++;Console.WriteLine("PASS "+label);}
    private static void Near(double actual,double expected,string label,double epsilon=1e-5)=>Check(Math.Abs(actual-expected)<epsilon,label);
    private static System.Collections.Generic.IEnumerable<T> Tree<T>(DependencyObject root)where T:DependencyObject{if(root is T t)yield return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
    private static void Capture(FrameworkElement target,string path){var frame=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){dc.DrawRectangle(Brushes.Black,null,new Rect(target.RenderSize));dc.DrawRectangle(new VisualBrush(target),null,new Rect(target.RenderSize));}frame.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(frame));using var file=File.Create(path);encoder.Save(file);}
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;
        app.Startup+=async(_,_)=>{Window? window=null;try{
            var regular=LyricWordMotion.Parameters.Create(180,false,false);
            Near(regular.Duration,1000,"ordinary words take at least 1000ms");Near(LyricWordMotion.At(regular,-100).Y,0,"unstarted word holds baseline");
            Near(LyricWordMotion.At(regular,500).Y,-.034232159,"CSS ease-out is solved on its x axis");Near(LyricWordMotion.At(regular,1000).Y,-.05,"ordinary word ends at minus .05em");Near(LyricWordMotion.At(regular,9000).Y,-.05,"finished word retains its raised position indefinitely");
            var held=LyricWordMotion.Parameters.Create(2400,false,false);Check(LyricWordMotion.At(held,1000).Y>-.05,"a long ordinary float uses its full word duration");
            var longWord=LyricWordMotion.Parameters.Create(2000,true,false);Near(longWord.Amount,.6,"long-note scale derives from reference duration");Near(longWord.Blur,4d/27,"long-note glow derives from reference duration");Near(LyricWordMotion.At(longWord,1000).Scale,1.06,"32-keyframe emphasis peaks at midpoint");
            var final=LyricWordMotion.Parameters.Create(2000,true,true);Near(final.Duration,2400,"last word receives the reference duration multiplier");Near(final.Amount,.96,"last word receives reference emphasis multiplier");
            Near(LyricWordMotion.At(final,20000).Y,-.05,"long note also holds its final raised position");Near(LyricWordMotion.At(final,20000).Scale,1,"long-note scale settles without a second peak");Near(LyricWordMotion.At(final,20000).Glow,0,"long-note glow settles while float remains");
            Check(LyricWordMotion.At(longWord,1000,1,3).Scale<LyricWordMotion.At(longWord,1000,0,3).Scale,"emphasized characters start at staggered media times");
            var parsed=MediaLyricsService.ParseYrc("[1000,5200](1000,300,0)慢(1300,400,0)慢(1700,4500,0)唱");var line=parsed.Lines.Single();
            Check(line.Text=="慢慢唱"&&line.Words.Count==3&&line.Words[2].End.TotalMilliseconds==6200,"YRC preserves real syllable starts and durations");
            Check(MediaLyricsService.ParseYrc("[0,100](10,0,0)x","[00:01]fallback").Lines.Single().Words.Count==0,"invalid word duration falls back to real line timestamps");
            Check(MediaLyricsService.Parse("[00:01]one line\n[00:05]next",null,false).Lines.All(l=>l.Words.Count==0),"ordinary LRC never fabricates equal word timing");
            var enhanced=MediaLyricsService.Parse("[00:01]<00:01.000>slow <00:02.200>rise<00:04.000>\n[00:05]next",null,false).Lines[0];Check(enhanced.Words.Count==2&&enhanced.Words[1].End.TotalSeconds==4,"enhanced LRC retains its true word intervals");
            var panel=new StackPanel{Margin=new Thickness(24)};var lyric=new SingingLyricLine{Height=50,Width=400,FontSize=32,Foreground=Brushes.White};panel.Children.Add(lyric);
            var slider=new Slider{Minimum=0,Maximum=100,Value=45,Width=320,Style=ControlCenterTokens.MediaProgress,Foreground=Brushes.Cyan};panel.Children.Add(slider);
            var toggle=new ControlCenterToggle();panel.Children.Add(toggle);
            window=new Window{Content=panel,Background=new SolidColorBrush(Color.FromRgb(35,35,39)),Width=470,Height=230,ShowInTaskbar=false};window.Show();await Task.Delay(100);window.UpdateLayout();
            lyric.Update(line,line.Text,1200,true);window.UpdateLayout();Capture(panel,Path.Combine(directory,"word-begin.png"));int builds=lyric.CacheBuilds;
            lyric.Update(line,line.Text,2500,true);window.UpdateLayout();Capture(panel,Path.Combine(directory,"long-note.png"));Check(lyric.CacheBuilds==builds,"media-time updates reuse frozen glyph geometry and glow textures");var words=(Array)typeof(SingingLyricLine).GetField("_words",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(lyric)!;var word=words.GetValue(2)!;var glyphs=(Array)word.GetType().GetField("Glyphs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(word)!;var glyph=glyphs.GetValue(0)!;var glow=(BitmapSource)glyph.GetType().GetField("Glow",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(glyph)!;var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(glow));using(var file=File.Create(Path.Combine(directory,"glow-cache.png")))encoder.Save(file);
            lyric.Update(line,line.Text,15000,true);window.UpdateLayout();Capture(panel,Path.Combine(directory,"line-held.png"));Check(lyric.Text==line.Text,"finished sentence stays in place until the next real line");
            lyric.Update(line,line.Text,1100,true);Check(lyric.MediaMilliseconds==1100&&lyric.CacheBuilds==builds,"backward seek reconstructs phase directly without stale animation clocks");
            long before=GC.GetAllocatedBytesForCurrentThread();var clock=Stopwatch.StartNew();for(int i=0;i<2000;i++)lyric.Update(line,line.Text,1100+i,true);clock.Stop();long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            Check(lyric.CacheBuilds==builds&&allocated<100000,"steady lyric ticks allocate no controls, geometry or textures");Console.WriteLine($"2000 media ticks {clock.Elapsed.TotalMilliseconds:0.00}ms, {allocated} bytes; display target {ControlMotion.RefreshRate:0}Hz");
            slider.ApplyTemplate();var track=(Track)slider.Template.FindName("PART_Track",slider);track.Thumb.ApplyTemplate();var knob=(System.Windows.Shapes.Ellipse)track.Thumb.Template.FindName("Knob",track.Thumb);Near(knob.Opacity,1,"progress knob is visible without hover");slider.IsEnabled=false;await Task.Delay(50);Near(knob.Opacity,1,"read-only progress also retains its position marker");
            toggle.IsOn=true;await Task.Delay(45);Check(toggle.Progress>0&&toggle.Progress<1,"switch visibly responds during its animation");toggle.IsOn=false;await Task.Delay(500);Near(toggle.Progress,0,"rapid switch reversal settles at its actual state",.002);
            var media=MediaFixture.Create() with{Position=TimeSpan.FromMilliseconds(1200),Lyrics=parsed};var host=new MediaLyricsView(_=>Task.CompletedTask);panel.Children.Add(host);host.Update(media);await Task.Delay(50);Check(host.RenderingActive,"visible playing lyrics use display composition updates");host.Update(media with{Playing=false});Check(!host.RenderingActive,"pause stops composition subscription");host.Update(media);host.Visibility=Visibility.Collapsed;Check(!host.RenderingActive,"hidden lyrics release rendering subscription");
            Console.WriteLine($"Passed {_count} lyric/input checks");result=0;
        }catch(Exception ex){Console.Error.WriteLine(ex);}finally{window?.Close();app.Shutdown(result);}};app.Run();return result;
    }
}
