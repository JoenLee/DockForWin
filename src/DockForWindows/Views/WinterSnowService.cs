using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Forms=System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed class WinterSnowService : IDisposable
{
    internal static WinterSnowService? Current {get;private set;}
    private readonly Func<DockSettings> _settings;
    private readonly DispatcherTimer _poll;
    private readonly List<SnowOverlay> _windows=new();
    private double _last;
    private bool _rendering,_disposed;
    private string _screens="";
    private readonly NativeMethods.WinEventProc _moved;
    private nint _moveHook,_stateHook;
    private LowLevelMouseHook? _mouse;
    private bool _sampleQueued;
    internal WinterSnowService(Func<DockSettings> settings)
    {
        _settings=settings;Current=this;
        _moved=(_,_,handle,objectId,childId,_,_)=>{
            if(objectId!=0||childId!=0||_disposed||_sampleQueued||!_windows.Any(w=>w.Tracks(handle)))return;
            _sampleQueued=true;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Render,()=>{
                _sampleQueued=false;if(_disposed)return;
                foreach(var window in _windows)window.Sample(_settings().SnowAccumulation);
                foreach(var cap in WinterSnowCap.Active)cap.Refresh();
            });
        };
        _poll=new DispatcherTimer(TimeSpan.FromMilliseconds(200),DispatcherPriority.Background,(_,_)=>Poll(),Dispatcher.CurrentDispatcher);
        _poll.Start();Poll();
    }
    private void Poll()
    {
        if(_disposed)return;
        var settings=_settings();
        if(!settings.SnowEnabled){Stop();foreach(var cap in WinterSnowCap.Active){cap.Snow.Clear();cap.Refresh();}return;}
        string signature=string.Join(";",Forms.Screen.AllScreens.Select(s=>s.Bounds.ToString()));
        if(signature!=_screens){Stop();_screens=signature;foreach(var screen in Forms.Screen.AllScreens){var window=new SnowOverlay(screen.Bounds);_windows.Add(window);window.Show();}}
        if(_moveHook==0)_moveHook=NativeMethods.SetWinEventHook(0x800B,0x800B,0,_moved,0,0,0);
        if(_stateHook==0)_stateHook=NativeMethods.SetWinEventHook(0x16,0x17,0,_moved,0,0,0);
        if(_mouse==null){var dispatcher=Dispatcher.CurrentDispatcher;_mouse=new LowLevelMouseHook((message,x,y)=>{
            if(message==0x201&&!_disposed)dispatcher.BeginInvoke(DispatcherPriority.Input,()=>ClearAt(new Point(x,y)));
            return false;
        },"Winter snow clicks");}
        bool animate=settings.Animations&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
        foreach(var window in _windows)window.Sample(settings.SnowAccumulation);
        if(animate&&!_rendering){_last=ControlMotion.Now;CompositionTarget.Rendering+=Frame;_rendering=true;}
        if(!animate&&_rendering){CompositionTarget.Rendering-=Frame;_rendering=false;}
    }
    private void Frame(object? sender,EventArgs args)
    {
        double now=ControlMotion.Now,dt=Math.Clamp(now-_last,0,.12);_last=now;
        foreach(var window in _windows)window.Advance(dt,_settings().SnowAmount);
        foreach(var cap in WinterSnowCap.Active)cap.Refresh();
    }
    internal void Clear(){foreach(var window in _windows)window.Clear();foreach(var cap in WinterSnowCap.Active){cap.Snow.Clear();cap.Refresh();}}
    internal void ClearAt(Point screen){if(_disposed)return;foreach(var window in _windows)window.ClearAt(screen);foreach(var cap in WinterSnowCap.Active)cap.Refresh();}
    internal int AirborneDebris=>_windows.Sum(w=>w.AirborneDebris);
    internal double FloorSnowTotal=>_windows.Sum(w=>w.FloorSnowTotal);
    private void Stop(){if(_rendering){CompositionTarget.Rendering-=Frame;_rendering=false;}if(_moveHook!=0){NativeMethods.UnhookWinEvent(_moveHook);_moveHook=0;}if(_stateHook!=0){NativeMethods.UnhookWinEvent(_stateHook);_stateHook=0;}_mouse?.Dispose();_mouse=null;foreach(var window in _windows)window.Close();_windows.Clear();_screens="";}
    public void Dispose(){if(_disposed)return;_disposed=true;_poll.Stop();Stop();foreach(var cap in WinterSnowCap.Active){cap.Snow.Clear();cap.Refresh();}if(Current==this)Current=null;}

    private sealed class SnowOverlay : Window
    {
        private struct Flake {internal double X,Y,Vx,Vy,Radius,Phase;internal int Layer;internal bool Debris;}
        private sealed class Landing {internal Rect Bounds;internal SnowLedge Snow=new();internal SnowMotion Motion=new();internal Geometry? Clip;internal bool Native,Floor;internal Geometry? Shape;}
        private readonly Flake[] _flakes=new Flake[600];
        private readonly Random _random=new();
        private readonly Dictionary<long,Landing> _normal=new();
        private readonly Dictionary<WinterSnowCap,Rect> _capBounds=new();
        private readonly Dictionary<WinterSnowCap,SnowMotion> _capMotion=new();
        private readonly HashSet<nint> _nativeHandles=new();
        private readonly List<Landing> _landings=new();
        private readonly Landing _floor=new(){Floor=true};
        private readonly System.Drawing.Rectangle _screen;
        private readonly SnowDrawing _drawing;
        private double _dpi=1,_time;
        private int _count;
        private bool _accumulate;
        internal bool Tracks(nint handle)=>_normal.ContainsKey(handle.ToInt64())||_nativeHandles.Contains(handle);
        internal int AirborneDebris=>_flakes.Take(_count).Count(f=>f.Debris);
        internal double FloorSnowTotal=>_floor.Snow.Total;
        internal SnowOverlay(System.Drawing.Rectangle screen)
        {
            _screen=screen;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;
            Background=Brushes.Transparent;ShowActivated=false;ShowInTaskbar=false;Topmost=true;IsHitTestVisible=false;
            Title="DockForWin Winter Snow";_drawing=new SnowDrawing(this);Content=_drawing;
            SourceInitialized+=(_,_)=>{
                var handle=new WindowInteropHelper(this).Handle;
                SetWindowLongPtrW(handle,-20,new nint(GetWindowLongPtrW(handle,-20).ToInt64()|0x20L|0x80L|0x08000000L));
                _dpi=Math.Max(96,GetDpiForWindow(handle))/96d;
                SetWindowPos(handle,new nint(-1),screen.X,screen.Y,screen.Width,screen.Height,0x10|0x40);
            };
        }
        private Rect Local(Rect physical)=>new((physical.X-_screen.X)/_dpi,(physical.Y-_screen.Y)/_dpi,physical.Width/_dpi,physical.Height/_dpi);
        internal void Sample(bool accumulate)
        {
            _dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;_accumulate=accumulate;_landings.Clear();_nativeHandles.Clear();
            foreach(var cap in WinterSnowCap.Active){var owner=Window.GetWindow(cap);if(owner!=null)_nativeHandles.Add(new WindowInteropHelper(owner).Handle);}
            var apps=ReadWindows(_nativeHandles);
            bool fullscreen=apps.Any(a=>a.Handle==GetForegroundWindow()&&a.Bounds.Left<=_screen.Left&&a.Bounds.Top<=_screen.Top&&a.Bounds.Right>=_screen.Right&&a.Bounds.Bottom>=_screen.Bottom);
            _drawing.Visibility=fullscreen?Visibility.Hidden:Visibility.Visible;
            var live=new HashSet<long>();
            var nativeClips=new Dictionary<nint,Geometry>();
            Geometry clip=new RectangleGeometry(new Rect(0,0,Math.Max(1,ActualWidth),Math.Max(1,ActualHeight)));
            foreach(var app in apps){
                if(app.Native){nativeClips[app.Handle]=clip;continue;}
                var rect=Local(app.Bounds);long key=app.Handle.ToInt64();live.Add(key);
                if(!_normal.TryGetValue(key,out var landing))_normal[key]=landing=new Landing();
                double shake=landing.Motion.Observe(rect.X,rect.Y,ControlMotion.Now);
                if(shake>0)Shed(landing.Snow,rect,strength:shake);
                if(landing.Bounds!=rect)landing.Shape=null;
                landing.Bounds=rect;landing.Snow.Width=Math.Max(1,rect.Width-10);landing.Clip=clip;_landings.Add(landing);
                clip=new CombinedGeometry(GeometryCombineMode.Exclude,clip,new RectangleGeometry(rect));
            }
            foreach(var key in _normal.Keys.Where(k=>!live.Contains(k)).ToArray()){
                var gone=_normal[key];Shed(gone.Snow,gone.Bounds,drop:true);_normal.Remove(key);
            }
            foreach(var cap in WinterSnowCap.Active){
                var parent=Window.GetWindow(cap);
                bool hidden=!cap.Target.IsLoaded||!cap.Target.IsVisible||cap.Target.ActualWidth<5||parent is DockWindow dock&&dock.IsDockHidden||parent!=null&&IsIconic(new WindowInteropHelper(parent).Handle);
                if(hidden){if(_capBounds.Remove(cap,out var old)){Shed(cap.Snow,old,drop:true);cap.Refresh();}_capMotion.Remove(cap);continue;}
                if(parent!=null)_nativeHandles.Add(new WindowInteropHelper(parent).Handle);
                try{
                    var p=cap.Target.PointToScreen(new Point());var q=cap.Target.PointToScreen(new Point(cap.Target.ActualWidth,cap.Target.ActualHeight));
                    var rect=Local(new Rect(p,q));if(!new Rect(0,0,Math.Max(1,ActualWidth),Math.Max(1,ActualHeight)).IntersectsWith(rect))continue;
                    if(!_capMotion.TryGetValue(cap,out var motion))_capMotion[cap]=motion=new SnowMotion();
                    double shake=motion.Observe(rect.X,rect.Y,ControlMotion.Now);
                    if(shake>0){Shed(cap.Snow,rect,strength:shake);cap.Refresh();}
                    _capBounds[cap]=rect;
                    cap.Snow.Width=Math.Max(1,rect.Width-10);
                    // Covered native surfaces receive no flakes; their snow is painted by their own visual tree.
                    var nativeClip=parent!=null&&nativeClips.TryGetValue(new WindowInteropHelper(parent).Handle,out var visible)?visible:clip;
                    _landings.Add(new Landing{Bounds=rect,Snow=cap.Snow,Native=true,Clip=nativeClip});
                }catch(InvalidOperationException){}
            }
            foreach(var cap in _capBounds.Keys.Where(c=>!WinterSnowCap.Active.Contains(c)).ToArray()){
                Shed(cap.Snow,_capBounds[cap],drop:true);_capBounds.Remove(cap);_capMotion.Remove(cap);
            }
            var floorBounds=new Rect(0,Math.Max(0,ActualHeight-1),Math.Max(1,ActualWidth),0);
            if(_floor.Bounds!=floorBounds){_floor.Bounds=floorBounds;_floor.Shape=null;}
            _floor.Snow.Width=Math.Max(1,floorBounds.Width-10);
            _landings.Add(_floor);
            if(!accumulate){foreach(var cap in WinterSnowCap.Active){cap.Snow.Clear();cap.Refresh();}foreach(var ledge in _normal.Values)ledge.Snow.Clear();_floor.Snow.Clear();}
            _drawing.InvalidateVisual();
        }
        internal void ClearAt(Point physical)
        {
            if(!_accumulate||_drawing.Visibility!=Visibility.Visible)return;
            var p=new Point((physical.X-_screen.X)/_dpi,(physical.Y-_screen.Y)/_dpi);
            foreach(var ledge in _landings){
                var r=ledge.Bounds;double fraction=(p.X-r.Left-5)/Math.Max(1,r.Width-10);
                if(fraction<0||fraction>1||ledge.Snow.HeightAt(fraction)<.2||p.Y<r.Top-ledge.Snow.HeightAt(fraction)-3||p.Y>r.Top+3)continue;
                if(ledge.Clip!=null&&!ledge.Clip.FillContains(new Point(p.X,r.Top+1)))continue;
                Shed(ledge.Snow,r,fraction);_drawing.InvalidateVisual();break;
            }
        }
        private void Shed(SnowLedge snow,Rect rect,double? fraction=null,double strength=1,bool drop=false)
        {
            int start=_count>0?_random.Next(_count):0;
            if(snow.Total>.1&&_count>0)for(int i=0;i<Math.Min(drop?65:18,_count);i++){
                int index=(start+i)%_count;ref var f=ref _flakes[index];Reset(ref f,false);
                f.X=rect.Left+5+(fraction.HasValue?Math.Clamp(fraction.Value+(_random.NextDouble()-.5)*70/Math.Max(1,rect.Width),0,1):_random.NextDouble())*Math.Max(1,rect.Width-10);
                f.Y=rect.Top-snow.HeightAt((f.X-rect.Left-5)/Math.Max(1,rect.Width-10));f.Vx=drop?(-12+_random.NextDouble()*24):(-70+_random.NextDouble()*140);f.Vy=drop?0:-20-_random.NextDouble()*25;f.Radius=1.3+_random.NextDouble()*2;f.Debris=true;
            }
            if(fraction.HasValue)snow.Remove(fraction.Value,55/Math.Max(1,rect.Width-10));else snow.Dislodge(strength);
        }
        private void Reset(ref Flake f,bool initial)
        {
            f.Debris=false;f.Layer=_random.Next(3);f.X=_random.NextDouble()*Math.Max(1,ActualWidth);
            f.Y=initial?_random.NextDouble()*Math.Max(1,ActualHeight):-8;
            f.Radius=.8+f.Layer*.65;f.Vy=24+f.Layer*22+_random.NextDouble()*12;f.Vx=-9+_random.NextDouble()*18;f.Phase=_random.NextDouble()*6.28;
        }
        internal void Advance(double dt,double amount)
        {
            if(_drawing.Visibility!=Visibility.Visible)return;
            int count=Math.Clamp((int)(220*amount*ActualWidth*ActualHeight/(1920*1080)),40,600);
            while(_count<count){Reset(ref _flakes[_count],true);_count++;}_count=count;
            _time+=dt;
            for(int i=0;i<_count;i++){
                ref var f=ref _flakes[i];double oldY=f.Y;if(f.Debris)f.Vy+=650*dt;f.X+=(f.Vx+Math.Sin(_time*.7+f.Phase)*12)*dt;f.Y+=f.Vy*dt;
                bool landed=false;
                if(_accumulate)foreach(var ledge in _landings){
                    if(f.Debris&&!ledge.Floor)continue;
                    var r=ledge.Bounds;if(f.X<r.Left+5||f.X>r.Right-5)continue;
                    double fraction=(f.X-r.Left-5)/Math.Max(1,r.Width-10);
                    double top=r.Top-ledge.Snow.HeightAt(fraction);
                    if(oldY<=top&&f.Y>=top&&(ledge.Clip==null||ledge.Clip.FillContains(new Point(f.X,r.Top+1)))){
                        ledge.Snow.Deposit(fraction,.7+f.Radius*.25);landed=true;break;
                    }
                }
                if(landed||f.Y>ActualHeight+10||f.X< -10||f.X>ActualWidth+10)Reset(ref f,false);
            }
            _drawing.InvalidateVisual();
        }
        internal void Clear(){foreach(var ledge in _normal.Values)ledge.Snow.Clear();_floor.Snow.Clear();_drawing.InvalidateVisual();}
        private sealed class SnowDrawing : FrameworkElement
        {
            private readonly SnowOverlay _owner;
            private static readonly Brush[] Ink={Frozen(100),Frozen(180),Frozen(240)};
            private static Brush Frozen(byte alpha){var b=new SolidColorBrush(Color.FromArgb(alpha,245,250,255));b.Freeze();return b;}
            internal SnowDrawing(SnowOverlay owner){_owner=owner;IsHitTestVisible=false;}
            protected override void OnRender(DrawingContext dc){
                var o=_owner;
                for(int i=0;i<o._count;i++){ref var f=ref o._flakes[i];dc.DrawEllipse(Ink[f.Layer],null,new Point(f.X,f.Y),f.Radius,f.Radius);}
                foreach(var ledge in o._landings){
                    if(ledge.Native||ledge.Snow.Total<.01)continue;
                    if(ledge.Clip!=null)dc.PushClip(ledge.Clip);
                    if(ledge.Shape==null||ledge.Snow.Dirty){ledge.Shape=WinterSnowCap.Shape(ledge.Snow,ledge.Bounds.X+5,ledge.Bounds.Top,Math.Max(1,ledge.Bounds.Width-10));ledge.Snow.Dirty=false;}dc.DrawGeometry(WinterSnowCap.Ink,null,ledge.Shape);
                    if(ledge.Clip!=null)dc.Pop();
                }
            }
        }
    }
    private readonly record struct AppWindow(nint Handle,Rect Bounds,bool Native);
    private static List<AppWindow> ReadWindows(HashSet<nint> nativeHandles){
        var result=new List<AppWindow>();
        EnumWindows((handle,_)=>{
            if(!IsWindowVisible(handle)||IsIconic(handle))return true;
            bool native=nativeHandles.Contains(handle);
            var cls=new StringBuilder(128);GetClassNameW(handle,cls,cls.Capacity);if(cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")return true;long ex=GetWindowLongPtrW(handle,-20).ToInt64();if(!native&&(ex&(0x80L|0x08000000L))!=0)return true;
            var name=new StringBuilder(256);GetWindowTextW(handle,name,name.Capacity);
            if(!native&&(name.Length==0||name.ToString()=="DockForWindows"))return true;
            if(DwmGetWindowAttribute(handle,14,out int cloaked,4)==0&&cloaked!=0)return true;
            if(DwmGetWindowAttribute(handle,9,out NativeRect rect,16)!=0)GetWindowRect(handle,out rect);
            if(rect.Right-rect.Left>80&&rect.Bottom-rect.Top>40)result.Add(new(handle,new Rect(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top),native));
            return true;
        },0);return result;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(nint handle,StringBuilder name,int count);
    private delegate bool EnumCallback(nint handle,nint data);
    [StructLayout(LayoutKind.Sequential)]private struct NativeRect{internal int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")]private static extern bool EnumWindows(EnumCallback callback,nint data);
    [DllImport("user32.dll")]private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")]private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetDpiForWindow(nint handle);
    [DllImport("user32.dll")]private static extern bool GetWindowRect(nint handle,out NativeRect rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowTextW(nint handle,StringBuilder text,int length);
    [DllImport("user32.dll")]private static extern nint GetWindowLongPtrW(nint handle,int index);
    [DllImport("user32.dll")]private static extern nint SetWindowLongPtrW(nint handle,int index,nint value);
    [DllImport("user32.dll")]private static extern bool SetWindowPos(nint handle,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("dwmapi.dll")]private static extern int DwmGetWindowAttribute(nint handle,int attribute,out NativeRect rect,int size);
    [DllImport("dwmapi.dll")]private static extern int DwmGetWindowAttribute(nint handle,int attribute,out int value,int size);
}
