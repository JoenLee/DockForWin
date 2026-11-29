using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Models;
using DockForWindows.Views;

internal static class WinterSnowChecks
{
    private static int count;
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);count++;Console.WriteLine("PASS "+text);}
    internal static int Run(string folder){
        Directory.CreateDirectory(folder);
        var settings=new DockSettings();Check(!settings.SnowEnabled,"snow defaults off for existing and fresh users");
        settings.SnowAmount=double.NaN;settings.Normalize();Check(settings.SnowAmount==1,"invalid snow amount normalizes");
        settings.SnowEnabled=true;settings.SnowAmount=2;var copy=settings.Copy();copy.SnowEnabled=false;Check(settings.SnowEnabled,"snow settings drafts are independent");
        var applied=new DockSettings();applied.ApplyPreferences(settings);Check(applied.SnowEnabled&&applied.SnowAmount==2,"save chain applies independent snow settings");
        Check(JsonSerializer.Deserialize<DockSettings>(JsonSerializer.Serialize(settings))!.SnowEnabled,"snow settings persist in existing JSON");
        var pile=new SnowLedge();for(int i=0;i<1000;i++)pile.Deposit(.5);
        Check(pile.Heights.All(x=>x>=0&&x<=15),"snow stays bounded during sustained snowfall");
        Check(!pile.Deposit(double.NaN)&&!pile.Deposit(-1),"invalid collision positions are rejected");
        pile.Clear();Check(pile.Total==0&&pile.Heights.All(x=>x==0),"clear removes all accumulated snow");
        Check(WinterSnowCap.Shape(pile,0,20,400).GetArea()<.001,"empty ledge paints no continuous white baseline");
        for(int j=0;j<60;j++)for(int i=0;i<96;i++)pile.Deposit(i/95d);
        Check(pile.Heights.Max()-pile.Heights.Min()>3,"saturated snow keeps irregular mounds instead of a flat roof");
        Check(pile.HeightAt(0)==0&&pile.HeightAt(1)==0,"snow tapers to zero at both edges");
        foreach(double width in new[]{150d,500d,1400d}){
            pile.Width=width;
            double slope=Enumerable.Range(1,95).Max(i=>Math.Abs(pile.HeightAt(i/95d)-pile.HeightAt((i-1)/95d))/(width/95));
            Check(slope<=.1401,"snow slopes stay shallow at surface width "+width);
        }
        var wide=new SnowLedge{Width=1400};for(int j=0;j<60;j++)for(int i=0;i<96;i++)wide.Deposit(i/95d);
        int peaks=Enumerable.Range(1,94).Count(i=>wide.HeightAt(i/95d)>2&&wide.HeightAt(i/95d)>wide.HeightAt((i-1)/95d)&&wide.HeightAt(i/95d)>=wide.HeightAt((i+1)/95d));
        Check(peaks>=4,"wide windows retain multiple broad snowbanks rather than stretching a single ridge");
        Check(Enumerable.Range(10,76).Min(i=>wide.HeightAt(i/95d))<1.6,"wide snowbanks include thin valleys without a continuous thick white strip");
        var snowVisual=new DrawingVisual();using(var dc=snowVisual.RenderOpen())dc.DrawGeometry(WinterSnowCap.Ink,null,WinterSnowCap.Shape(pile,8,36,400));
        var snowBitmap=new RenderTargetBitmap(416,40,96,96,PixelFormats.Pbgra32);snowBitmap.Render(snowVisual);
        var contact=new byte[416*4];snowBitmap.CopyPixels(new Int32Rect(0,35,416,1),contact,416*4,0);
        Check(Enumerable.Range(0,416).All(i=>contact[i*4+3]<160),"contact row feathers instead of forming an opaque white seam");
        snowBitmap.CopyPixels(new Int32Rect(0,36,416,1),contact,416*4,0);
        Check(Enumerable.Range(0,416).All(i=>contact[i*4+3]==0),"snow paints no white lip below the surface edge");
        double before=pile.Total,edge=pile.Heights[4];pile.Remove(.5,.15);
        Check(pile.Total<before&&pile.Heights[4]==edge,"click clears a local patch while retaining surrounding snow");
        before=pile.Total;pile.Dislodge(.4);Check(Math.Abs(pile.Total-before*.6)<.0001,"shake retains snow that did not dislodge");
        var motion=new SnowMotion();double shake=0;
        for(int i=0;i<80;i++)shake=Math.Max(shake,motion.Observe(i*.5,0,i*.02));
        Check(shake==0,"gentle dragging preserves accumulated snow");
        for(int i=80;i<100;i++)shake=Math.Max(shake,motion.Observe(40+(i%2)*40,0,i*.02));
        Check(shake>0,"rapid reversals dislodge snow according to acceleration");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async(_,_)=>{try{
            var host=new WidgetHost(WidgetRegistry.Get("clock-classic"),2.5){LayoutTransform=new ScaleTransform(.85,.85)};host.SetData(new(new(),new()));
            var panel=host.CreateSnowDesktopContent();
            var window=new Window{Title="Winter integration acceptance",Content=panel,Background=Brushes.Black,WindowStyle=WindowStyle.None,AllowsTransparency=true,ShowInTaskbar=false,Width=host.Width*.85+48,Height=host.Height*.85+48,Left=50,Top=100,Topmost=true};
            window.Show();var normal=new Window{Title="Winter ordinary window acceptance",Left=50,Top=450,Width=700,Height=200,Background=Brushes.Black,ShowInTaskbar=false};normal.Show();
            using(var winter=new WinterSnowService(()=>settings)){
                await Task.Delay(600);Check(WinterSnowCap.Active.Count>0,"desktop hosts register native snow surfaces");
                Check(Application.Current.Windows.Cast<Window>().Any(w=>w.Title=="DockForWin Winter Snow"),"enabled creates per-monitor overlays");
                var cap=WinterSnowCap.Active.First();for(int i=0;i<96;i++)for(int j=0;j<12;j++)cap.Snow.Deposit(i/95d);
                cap.Refresh();await Task.Delay(600);
                double peak=Enumerable.Range(0,96).MaxBy(i=>cap.Snow.HeightAt(i/95d))/95d;
                var at=cap.Target.TranslatePoint(new Point(cap.Target.ActualWidth*peak,0),window);
                var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine(folder,"native-cap.png")))encoder.Save(output);
                var pixel=new byte[4];bitmap.CopyPixels(new Int32Rect((int)at.X,(int)(at.Y-cap.Snow.HeightAt(peak)*.7),1,1),pixel,4,0);
                Check(pixel[0]>180&&pixel[1]>180&&pixel[2]>180,"native widget snow renders above the actual card without clipping");
                before=cap.Snow.Total;var screen=cap.Target.PointToScreen(new Point(cap.Target.ActualWidth*peak,-cap.Snow.HeightAt(peak)*.5));winter.ClearAt(screen);
                Check(cap.Snow.Total<before&&cap.Snow.Total>0,"live click path removes native snow locally");
                Check(winter.AirborneDebris>0,"cleared snow becomes falling particles");
                winter.Clear();Check(cap.Snow.Total==0,"clear reaches native caps");
                await Task.Delay(8000);Check(cap.Snow.Total>0,"real falling flakes accumulate on native widget surfaces");
                Check(winter.FloorSnowTotal>0,"screen bottom catches real falling snow");
                before=cap.Snow.Total;for(int i=0;i<16;i++){window.Left+=.5;await Task.Delay(20);}
                Check(cap.Snow.Total>=before*.99,"real gentle window movement carries the native pile without clearing it");
                normal.WindowState=WindowState.Minimized;await Task.Delay(160);
                Check(winter.AirborneDebris>0,"ordinary application minimization releases its naturally accumulated snow");
                window.WindowState=WindowState.Minimized;await Task.Delay(220);
                Check(cap.Snow.Total==0&&winter.AirborneDebris>0,"minimizing releases native accumulated snow into free fall");
                window.WindowState=WindowState.Normal;await Task.Delay(100);
                winter.Clear();Check(winter.FloorSnowTotal==0,"clear also removes the screen bottom snowbank");
                settings.SnowEnabled=false;await Task.Delay(300);
                Check(!Application.Current.Windows.Cast<Window>().Any(w=>w.Title=="DockForWin Winter Snow"),"disable destroys overlay windows");
                Check(cap.Snow.Total==0,"disable removes accumulated snow");
                settings.SnowEnabled=true;await Task.Delay(300);
                Check(Application.Current.Windows.Cast<Window>().Any(w=>w.Title=="DockForWin Winter Snow"),"rapid off/on rebuilds cleanly");
            }
            Check(!Application.Current.Windows.Cast<Window>().Any(w=>w.Title=="DockForWin Winter Snow"),"dispose removes all overlays and rendering subscription");
            normal.Close();window.Close();await Task.Delay(50);Check(WinterSnowCap.Active.Count==0,"closed hosts release snow registrations");
            File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(new{Passed=count,Failed=0}));app.Shutdown();
        }catch(Exception ex){Console.WriteLine(ex);File.WriteAllText(Path.Combine(folder,"failure.txt"),ex.ToString());app.Shutdown(1);}};
        return app.Run();
    }
}
