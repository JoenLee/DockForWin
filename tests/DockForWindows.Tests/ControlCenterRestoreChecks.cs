using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.Views;

internal static class ControlCenterRestoreChecks
{
    private const BindingFlags F=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private static int count;
    private static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    private static void Set(object o,string name,object value)=>o.GetType().GetField(name,F)!.SetValue(o,value);
    private static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    [DllImport("user32.dll")]private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]private static extern void mouse_event(uint flags,uint x,uint y,uint data,nuint extra);
    private static async Task Click(Point p){Check(SetCursorPos((int)p.X,(int)p.Y),"native cursor reaches test point");mouse_event(2,0,0,0,0);await Task.Delay(20);mouse_event(4,0,0,0,0);await Task.Delay(90);}
    private static System.Collections.Generic.IEnumerable<T> Tree<T>(DependencyObject o)where T:DependencyObject{if(o is T t)yield return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++)foreach(var c in Tree<T>(VisualTreeHelper.GetChild(o,i)))yield return c;}
    private static void Draw(FrameworkElement element,string file){var v=new DrawingVisual();using(var dc=v.RenderOpen()){dc.DrawRectangle(Brushes.Black,null,new Rect(element.RenderSize));dc.DrawRectangle(new VisualBrush(element),null,new Rect(element.RenderSize));}var bitmap=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(v);if(file.Length>0){var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var output=File.Create(file);encoder.Save(output);}}
    private static double GlyphY(SingingLyricLine line){var words=Field<Array>(line,"_words");var glyphs=Field<Array>(words.GetValue(0)!,"Glyphs");return Field<MatrixTransform>(glyphs.GetValue(0)!,"Transform").Matrix.OffsetY;}
    internal static int Inspect(string output)=>Task.Run(async()=>{
        using var media=new MediaControlService();await media.Initialize();var state=await media.Read();var native=await NeteasePlaybackReader.Read();var lyrics=state is null?null:await MediaLyricsService.Get(state);
        var data=new{state?.Title,state?.Artist,state?.SourceApp,state?.SongId,state?.Playing,state?.Position,state?.Duration,LyricSource=lyrics?.Source,Lines=lyrics?.Lines.Count,WordLines=lyrics?.Lines.Count(l=>l.Words.Count>0),Words=lyrics?.Lines.Sum(l=>l.Words.Count),lyrics?.Error,NativeId=native?.SongId,NativeTitle=native?.Title};
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);File.WriteAllText(output,JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(JsonSerializer.Serialize(data));return 0;
    }).GetAwaiter().GetResult();
    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;var cursor=System.Windows.Forms.Cursor.Position;var entryBounds=ControlCenterEntryService.AccessoryBounds;
        app.Startup+=async(_,_)=>{ControlCenterWindow? center=null;Window? background=null;Window? lyricHost=null;try{
            background=new Window{Left=40,Top=40,Width=200,Height=120,Title="Blank click fixture",ShowInTaskbar=false,Background=Brushes.SlateGray};background.Show();
            var settings=new DockSettings{Animations=true,Theme=DockTheme.Glass};
            for(int i=0;i<6;i++){
                center=new ControlCenterWindow(settings);center.Show();await Task.Delay(220);
                if(i is 1 or 2 or 5){center.OpenMedia();await Task.Delay(i==1?100:350);Set(center,"_returnPress",true);center.CaptureMouse();}
                if(i==2){Set(center,"_dismissRequested",true);Set(center,"_closeRequestedAt",ControlMotion.Now-2);}
                if(i==4){var p=background.PointToScreen(new Point(70,55));ControlCenterEntryService.AccessoryBounds=new Rect(p.X-10,p.Y-10,20,20);}
                if(i==5){var surface=Field<DockSurface>(center,"_detailSurface");await Click(surface.PointToScreen(new Point(10,surface.ActualHeight/2)));}else if(i==3){var heading=(FrameworkElement)Field<Grid>(center,"_root").Children[0];await Click(heading.PointToScreen(new Point(40,heading.ActualHeight/2)));}else await Click(background.PointToScreen(new Point(70,55)));
                if(i==4){Check(center.IsVisible&&!Field<bool>(center,"_dismissRequested"),"dedicated taskbar entry is not double-handled as an outside click");ControlCenterEntryService.AccessoryBounds=entryBounds;await Click(background.PointToScreen(new Point(70,55)));}
                if(i is 1 or 5){Check(center.IsVisible&&!Field<bool>(center,"_detailVisible")&&!Field<bool>(center,"_dismissRequested"),"secondary blank returns exactly one level despite stale capture: "+i);await Task.Delay(450);await Click(background.PointToScreen(new Point(70,55)));}
                Check(Field<bool>(center,"_dismissRequested"),"outside blank requests close promptly: "+i);
                for(int n=0;n<35&&center.IsVisible;n++)await Task.Delay(40);
                Check(!center.IsVisible,"outside blank closes main, opening detail or stalled close: "+i);
                Check(MouseCaptureReleased(center),"close releases stale mouse capture: "+i);center=null;
            }
            center=new ControlCenterWindow(settings);center.Show();await Task.Delay(450);Field<System.Windows.Threading.DispatcherTimer>(center,"_mediaPoll").Stop();var backend=Field<MediaControlService>(center,"_media");backend.Changed-=(Action)Delegate.CreateDelegate(typeof(Action),center,center.GetType().GetMethod("MediaChanged",F)!);for(int i=0;i<40&&Field<bool>(center,"_mediaReading");i++)await Task.Delay(30);Set(center,"_mediaReading",true);
            var state=MediaFixture.Create() with{CanSeek=false,CanPlay=false,Playing=false,Lyrics=MediaLyricsService.Parse("[00:00]中文逐句歌词也会上浮\n[00:10]下一句",null,false)};Set(center,"_mediaState",state);center.OpenMedia();await Task.Delay(750);center.UpdateLayout();
            Check(!Tree<MusicHalo>(center).Any(),"control center has no album halo");var view=Field<object>(center,"_detailPlayer");var progress=Field<Slider>(view,"Progress");Check(progress.Foreground is SolidColorBrush,"progress and marker use solid ink");var lyrics=Field<MediaLyricsView>(view,"Lyrics");Check(ReferenceEquals(lyrics.Parent,Field<Grid>(view,"Root")),"lyrics have no capsule frame");
            progress.ApplyTemplate();var track=(Track)progress.Template.FindName("PART_Track",progress);track.Thumb.ApplyTemplate();var knob=(System.Windows.Shapes.Ellipse)track.Thumb.Template.FindName("Knob",track.Thumb);
            SetCursorPos((int)progress.PointToScreen(new Point(20,8)).X,(int)progress.PointToScreen(new Point(20,8)).Y);await Task.Delay(180);SetCursorPos(70,80);await Task.Delay(250);
            Check(knob.RenderTransform.Value.IsIdentity&&Math.Abs(knob.ActualWidth-knob.ActualHeight)<.1&&knob.Opacity==1,"marker remains round and visible after pointer leaves");
            await Click(progress.PointToScreen(new Point(progress.ActualWidth/2,progress.ActualHeight/2)));Check(center.IsVisible&&!Field<bool>(center,"_dismissRequested"),"inside read-only progress is not mistaken for outside blank");
            center.Dismiss();await Task.Delay(700);center=null;
            var line=new SingingLyricLine{Width=340,Height=50,FontSize=24,Foreground=Brushes.White};lyricHost=new Window{Width=380,Height=110,Content=line,Background=Brushes.Black,ShowInTaskbar=false};lyricHost.Show();await Task.Delay(100);var plain=MediaLyricsService.Parse("[00:01]中文逐句歌词也会上浮\n[00:06]下一句",null,false).Lines[0];
            line.Update(plain,plain.Text,1000,true,6000);lyricHost.UpdateLayout();Draw(line,"");await Task.Delay(60);double before=GlyphY(line);int builds=line.CacheBuilds;
            line.Update(plain,plain.Text,3500,true,6000);Draw(line,Path.Combine(output,"chinese-line-motion.png"));await Task.Delay(60);Console.WriteLine("Chinese glyph y="+before+" -> "+GlyphY(line)+" cache="+builds+"/"+line.CacheBuilds);Check(GlyphY(line)<before-.2&&line.CacheBuilds==builds,"Chinese line-only lyrics rise without invented word timestamps or cache rebuilds");
            line.Update(plain,plain.Text,9000,true,6000);Draw(line,"");await Task.Delay(60);double held=GlyphY(line);line.Update(plain,plain.Text,12000,true,6000);Draw(line,"");Check(Math.Abs(GlyphY(line)-held)<.001,"Chinese sentence retains raised endpoint");
            Console.WriteLine($"Passed {count} restoration checks");result=0;
        }catch(Exception ex){Console.Error.WriteLine(ex);}finally{ControlCenterEntryService.AccessoryBounds=entryBounds;center?.Dismiss();lyricHost?.Close();background?.Close();SetCursorPos(cursor.X,cursor.Y);app.Shutdown(result);}};app.Run();return result;
    }
    private static bool MouseCaptureReleased(Window window)=>System.Windows.Input.Mouse.Captured!=window;
}
