using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.Views;
using MediaState=DockForWindows.Services.MediaState;

internal static class MusicPlayerLayoutChecks
{
    private const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    private static T Field<T>(object owner,string name){if(owner is null)throw new Exception("Null owner for "+name);var field=owner.GetType().GetField(name,F)??throw new Exception("Missing field "+name);return (T)field.GetValue(owner)!;}
    private static void Set(object owner,string name,object value)=>owner.GetType().GetField(name,F)!.SetValue(owner,value);
    private static int count;
    private static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    [DllImport("user32.dll")]private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]private static extern void mouse_event(uint flags,uint x,uint y,uint data,nuint extra);
    private static async Task Click(Point at){SetCursorPos((int)at.X,(int)at.Y);mouse_event(2,0,0,0,0);await Task.Delay(20);mouse_event(4,0,0,0,0);await Task.Delay(300);}
    private static System.Collections.Generic.IEnumerable<T> Children<T>(DependencyObject root)where T:DependencyObject{if(root is T found)yield return found;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Children<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;
        app.Startup+=async(_,_)=>{ControlCenterWindow? center=null;Window? background=null;string previous=UiText.IsEnglish?"en-US":"zh-CN";var cursor=System.Windows.Forms.Cursor.Position;try{
            ParserChecks();UiText.SetLanguage("en-US");foreach(string label in new[]{"桌面抽屉","搜索文件名或后缀","快捷方式","图片","文档","视频","音频","压缩包","程序与安装包","代码与配置","字体","磁盘映像","其他文件","抽屉中暂无文件","没有匹配的文件","将文件拖入"})Check(UiText.Get(label)!=label,"drawer English: "+label);
            Check(UiText.Format($"{2} 个项目未收纳：只能拖入桌面原有文件").StartsWith("2 items"),"drawer interpolated status uses translated format");
            background=new Window{Left=40,Top=40,Width=220,Height=130,Title="Outside click fixture",Background=Brushes.SlateGray,ShowInTaskbar=false};background.Show();
            var settings=new DockSettings{Animations=false,Theme=DockTheme.Glass,InterfaceTheme=InterfaceTheme.Dark};
            center=new ControlCenterWindow(settings);center.Show();await Task.Delay(300);Field<DispatcherTimer>(center,"_mediaPoll").Stop();var backend=Field<MediaControlService>(center,"_media");backend.Changed-=(Action)Delegate.CreateDelegate(typeof(Action),center,center.GetType().GetMethod("MediaChanged",F)!);for(int i=0;i<60&&Field<bool>(center,"_mediaReading");i++)await Task.Delay(50);Set(center,"_mediaReading",true);
            var fixture=MediaFixture.Create();
            var state=fixture with{Title="A very long title stays inside the album margins",Artist="Artist",CanPlay=false,CanPrevious=false,CanNext=false,CanSeek=false,Position=TimeSpan.FromSeconds(12),Duration=TimeSpan.FromSeconds(180),Lyrics=MediaLyricsService.Parse("[00:00]The opening lyric\n[00:10]One single singing lyric line\n[00:20]The following lyric",null,false)};
            Set(center,"_mediaState",state);Set(center,"_mediaObservedAt",Field<System.Diagnostics.Stopwatch>(center,"_runtime").Elapsed.TotalSeconds);center.OpenMedia();await Task.Delay(350);center.UpdateLayout();
            var details=Field<Grid>(center,"_details");Size original=details.RenderSize;var view=Field<object>(center,"_detailPlayer");var root=Field<Grid>(view,"Root");var art=Field<Border>(view,"Art");var title=Field<TextBlock>(view,"Title");var artist=Field<TextBlock>(view,"Artist");var cover=art.TransformToVisual(details).TransformBounds(new Rect(art.RenderSize));var marquee=Field<MediaMarquee>(view,"TitleMarquee");var titleBounds=marquee.TransformToVisual(details).TransformBounds(new Rect(marquee.RenderSize));var artistBounds=artist.TransformToVisual(details).TransformBounds(new Rect(artist.RenderSize));
            Check(Math.Abs(cover.Left-titleBounds.Left)<.5&&Math.Abs(cover.Left-artistBounds.Left)<.5,"album and metadata share the same left inset");Check(titleBounds.Right<=cover.Right+.5&&artistBounds.Right<=cover.Right+.5,"metadata remains inside the album's right inset");
            var heading=Field<TextBlock>(center,"_detailTitle");var headingBounds=heading.TransformToVisual(details).TransformBounds(new Rect(heading.RenderSize));Check(Math.Abs(headingBounds.Left-cover.Left)<.5,"Playing heading aligns with the album");
            var lyrics=Field<MediaLyricsView>(view,"Lyrics");Check(lyrics.SingleLine&&lyrics.Content is SingingLyricLine,"detail lyric region contains one singing line");var lyric=Field<SingingLyricLine>(lyrics,"_single");Console.WriteLine("LYRIC "+lyric.Text+" state="+Field<MediaState>(lyrics,"_media"));Screen(center,Path.Combine(output,"player-before-check.png"));Check(lyric.Text=="One single singing lyric line","current line follows the actual timeline");
            int builds=lyric.CacheBuilds;double mediaMs=lyric.MediaMilliseconds;await Task.Delay(120);Check(lyric.MediaMilliseconds>mediaMs&&lyric.CacheBuilds==builds,"media clock advances without rebuilding cached line geometry");lyrics.Update(state with{Playing=false});mediaMs=lyric.MediaMilliseconds;await Task.Delay(100);Check(Math.Abs(lyric.MediaMilliseconds-mediaMs)<.001,"paused lyrics hold the real playback position");lyrics.Update(state);
            Check(Field<Slider>(view,"Progress").Foreground is SolidColorBrush,"progress and position marker use solid theme ink");Check(view.GetType().GetField("Halo",F) is null,"control center album has no halo");
            var ordered=root.Children.Cast<FrameworkElement>().OrderBy(Grid.GetRow).Select(e=>e.TransformToVisual(root).TransformBounds(new Rect(e.RenderSize))).ToArray();for(int i=1;i<ordered.Length;i++)Check(ordered[i].Top>=ordered[i-1].Bottom+7,"player sections have usable spacing");var expected=ControlCenterLayout.Size(ControlCardShape.Large,Field<ControlCenterOptions>(center,"_options").Geometry,ControlModule.Media);Check(Math.Abs(details.ActualWidth-expected.Width)<.5&&Math.Abs(details.ActualHeight-expected.Height)<.5,"music card keeps the existing 4x7 specification");
            Screen(center,Path.Combine(output,"player.png"));var slider=Field<Slider>(view,"Progress");Console.WriteLine("PROGRESS click="+slider.PointToScreen(new Point(slider.ActualWidth/2,slider.ActualHeight/2))+" surface="+Field<DockSurface>(center,"_detailSurface").RenderSize+" point="+Field<DockSurface>(center,"_detailSurface").PointFromScreen(slider.PointToScreen(new Point(slider.ActualWidth/2,slider.ActualHeight/2))));await Click(slider.PointToScreen(new Point(slider.ActualWidth/2,slider.ActualHeight/2)));Console.WriteLine("AFTER visible="+center.IsVisible+" dismiss="+Field<bool>(center,"_dismissRequested")+" detail="+Field<bool>(center,"_detailVisible"));Check(center.IsVisible&&!Field<bool>(center,"_dismissRequested"),"inside progress hit zone does not dismiss the player");
            await Click(background.PointToScreen(new Point(80,60)));Console.WriteLine("OUTSIDE visible="+center.IsVisible+" dismiss="+Field<bool>(center,"_dismissRequested")+" watcher="+(Field<OutsideClickWatcher?>(center,"_outsideClick") is not null));Check(center.IsVisible&&!Field<bool>(center,"_detailVisible")&&!Field<bool>(center,"_dismissRequested"),"native secondary outside blank returns to main");await Click(background.PointToScreen(new Point(80,60)));Check(!center.IsVisible,"next outside blank dismisses main");Check(Field<OutsideClickWatcher?>(center,"_outsideClick") is null,"closed control center releases the global mouse watcher");center=null;
            center=new ControlCenterWindow(settings);center.Show();await Task.Delay(200);await Click(background.PointToScreen(new Point(80,60)));Check(!center.IsVisible,"native outside click also dismisses the main control center");center=null;
            Console.WriteLine(count+" player/translation checks passed");result=0;
        }catch(Exception ex){Console.WriteLine(ex);}finally{center?.Dismiss();background?.Close();SetCursorPos(cursor.X,cursor.Y);UiText.SetLanguage(previous);app.Shutdown();}};app.Run();return result;
    }
    private static void ParserChecks()
    {
        var reader=new NeteasePlaybackReader();string Event(long order,string body)=>$"[7:1:1205/120000:{order}:INFO]【playing】,{body}";
        reader.ApplyLine(Event(10,"\"playOneTrackInPlayingList\",{\"track\":{\"id\":123,\"name\":\"Track\",\"artists\":[{\"name\":\"Artist\"}],\"duration\":240000}}"),7);
        reader.ApplyLine(Event(20,"\"native播放资源load完成\",{\"songId\":\"123\"}"),7);reader.ApplyLine(Event(30,"\"setPlayingPosition\",47.5"),7);reader.ApplyLine(Event(40,"\"native播放state\",2"),7);
        var current=reader.Current();Check(current is {SongId:123,Title:"Track",Playing:false}&&current.Duration.TotalSeconds==240&&Math.Abs(current.Position.TotalSeconds-47.5)<.05,"native load/seek/pause yields real position and duration");reader.ApplyLine(Event(50,"\"setPlayingPosition\",200"),8);reader.ApplyLine(Event(5,"\"setPlayingPosition\",200"),7);Check(Math.Abs(reader.Current()!.Position.TotalSeconds-47.5)<.05,"other process and stale events cannot move the timeline");reader.ApplyLine(Event(60,"\"setPlayingPosition\",NaN"),7);Check(double.IsFinite(reader.Current()!.Position.TotalSeconds),"native invalid numbers do not corrupt progress");
        reader.ApplyLine(Event(70,"\"native播放资源load完成\",{\"songId\":456}"),7);Check(reader.Current() is {SongId:456,Title:""}&&reader.Current()!.Duration==TimeSpan.Zero,"track switch clears stale metadata");
        string queue="{\"list\":[{\"id\":1,\"other\":\""+new string('x',70000)+"\"},{\"id\":456,\"name\":\"Current\",\"duration\":123456,\"artists\":[{\"name\":\"Singer\"}]}]}";using var input=new MemoryStream(Encoding.UTF8.GetBytes(queue));var found=NeteasePlaybackReader.FindQueueTrack(input,"list",456);Check(found is {SongId:456,Title:"Current"}&&Math.Abs(found.Duration.TotalSeconds-123.456)<.001,"bounded streaming queue lookup matches ID across input chunks");
        Check(Enumerable.Range(0,256).Select(i=>NeteasePlaybackReader.Decode((byte)i)).Distinct().Count()==256,"event byte transform is reversible");
    }
    private static void Screen(FrameworkElement view,string path){var p=view.PointToScreen(new Point());var dpi=VisualTreeHelper.GetDpi(view);using var bitmap=new System.Drawing.Bitmap((int)(view.ActualWidth*dpi.DpiScaleX),(int)(view.ActualHeight*dpi.DpiScaleY));using(var g=System.Drawing.Graphics.FromImage(bitmap))g.CopyFromScreen((int)p.X,(int)p.Y,0,0,bitmap.Size);bitmap.Save(path);}
}
