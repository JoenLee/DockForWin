using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DockForWindows.Services;

// The tray hit rectangles come from UI Automation on a worker; the mouse hook only reads that cached
// snapshot, on its own thread, so a busy WPF frame can never stall the mouse for the whole session.
public sealed class ControlCenterEntryService : IDisposable
{
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]private static extern bool RegisterHotKey(nint window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]private static extern bool UnregisterHotKey(nint window,int id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindow(string className,string? title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindowEx(nint parent,nint after,string className,string? title);
    private readonly Func<bool>? _scanNative;
    private readonly Action<string>? _notify;private readonly Func<string>? _hotkey; private string _registeredHotkey="";
    private readonly Dispatcher _dispatcher;private readonly Action _toggle;private readonly Func<bool> _enabled;private readonly LowLevelMouseHook _mouse;private readonly HwndSource _messages;private readonly DispatcherTimer _refresh;
    internal static Rect AccessoryBounds=Rect.Empty,NetworkAnchor=Rect.Empty;
    internal static Rect FallbackTrayAnchor()
    {
        nint bar=FindWindow("Shell_TrayWnd",null),tray=bar==0?0:FindWindowEx(bar,0,"TrayNotifyWnd",null);
        if(tray==0||!NativeMethods.GetWindowRect(tray,out var r))return Rect.Empty;
        double height=r.Bottom-r.Top;
        return new Rect(r.Left-Math.Min(16,height*.3),r.Top,Math.Max(1,r.Right-r.Left),Math.Max(1,height));
    }
    internal static event Action<Rect>? NetworkAnchorChanged;
    // Raised after every scan, and when the pointer reaches a taskbar, so the accessory can return above the taskbar.
    internal static event Action? AccessoryRaise;
    internal static bool IsDedicatedButton(Point point)=>!AccessoryBounds.IsEmpty&&AccessoryBounds.Contains(point);
    // Written on the UI thread, read on the hook thread.
    private volatile Rect[] _targets=Array.Empty<Rect>(),_bars=Array.Empty<Rect>();private volatile bool _intercept;
    // The UI Automation walk of the taskbars costs explorer and this process tens of milliseconds each time. It runs
    // every few seconds in the background, and again (at most once a second) while the pointer is on a taskbar, so
    // the click targets are fresh when they can actually be clicked.
    private static readonly TimeSpan BackgroundScan=TimeSpan.FromSeconds(5);private long _lastScan;private int _hoverScanQueued;
    private bool _disposed,_busy,_swallowUp;
    public bool HotkeyRegistered {get;private set;}
    public bool MouseHookActive=>_mouse.Active;public int TaskbarTargetCount=>_targets.Length;
    public ControlCenterEntryService(Dispatcher dispatcher,Action toggle,Func<bool> enabled,Func<string>? hotkey=null,Action<string>? notify=null,Func<bool>? scanNative=null)
    {
        _scanNative=scanNative;_dispatcher=dispatcher;_toggle=toggle;_enabled=enabled;_hotkey=hotkey;_notify=notify;_intercept=enabled();
        _messages=new HwndSource(new HwndSourceParameters("DockForWindows.ControlCenter.Messages"){ParentWindow=new nint(-3),Width=0,Height=0,WindowStyle=0});
        _messages.AddHook((nint h,int message,nint w,nint l,ref bool handled)=>{if(message==0x312&&w==0xD0C){handled=true;_toggle();}return 0;});
        UpdateHotkey();
        _mouse=new LowLevelMouseHook(OnMouse,"DockForWindows.TrayClicks");
        _refresh=new DispatcherTimer{Interval=BackgroundScan};_refresh.Tick+=async(_,_)=>await RefreshTargets();_refresh.Start();_ = RefreshTargets();
    }
    private async Task RefreshTargets()
    {
        if(_busy||_disposed)return;UpdateHotkey();
        if(_scanNative?.Invoke()==false){_targets=Array.Empty<Rect>();_bars=Array.Empty<Rect>();_intercept=false;return;}
        _intercept=_enabled();_busy=true;Volatile.Write(ref _lastScan,Environment.TickCount64);
        try
        {
            var rects=await Task.Run(()=>
            {
                var list=new List<Rect>();var trayAnchor=Rect.Empty;var bars=new List<Rect>();
                // One cached round trip per taskbar instead of one cross-process call per property per element.
                var cache=new CacheRequest{AutomationElementMode=AutomationElementMode.None};cache.Add(AutomationElement.ClassNameProperty);cache.Add(AutomationElement.NameProperty);cache.Add(AutomationElement.BoundingRectangleProperty);
                foreach(AutomationElement taskbar in AutomationElement.RootElement.FindAll(TreeScope.Children,new OrCondition(new PropertyCondition(AutomationElement.ClassNameProperty,"Shell_TrayWnd"),new PropertyCondition(AutomationElement.ClassNameProperty,"Shell_SecondaryTrayWnd"))))
                { var handle=new nint(taskbar.Current.NativeWindowHandle);if(handle==0)continue;
                if(NativeMethods.GetWindowRect(handle,out var barRect))bars.Add(new Rect(barRect.Left,barRect.Top,Math.Max(0,barRect.Right-barRect.Left),Math.Max(0,barRect.Bottom-barRect.Top)));
                try{var bar=AutomationElement.FromHandle(handle);AutomationElementCollection elements;using(cache.Activate())elements=bar.FindAll(TreeScope.Descendants,System.Windows.Automation.Condition.TrueCondition);
                    foreach(AutomationElement element in elements){var current=element.Cached;if(!current.ClassName.StartsWith("SystemTray.",StringComparison.Ordinal))continue;string name=current.Name;
                    if(trayAnchor.IsEmpty&&!current.BoundingRectangle.IsEmpty&&current.BoundingRectangle.Width>0)trayAnchor=current.BoundingRectangle;
                    if(name.StartsWith("网络",StringComparison.Ordinal)||name.StartsWith("音量",StringComparison.Ordinal)||name.StartsWith("电源",StringComparison.Ordinal)||name.StartsWith("Network",StringComparison.OrdinalIgnoreCase)||name.StartsWith("Speakers",StringComparison.OrdinalIgnoreCase)||name.StartsWith("Volume",StringComparison.OrdinalIgnoreCase)||name.StartsWith("Battery",StringComparison.OrdinalIgnoreCase))
                    {var r=current.BoundingRectangle;if(!r.IsEmpty&&r.Width>0)list.Add(r);}}
                }catch(ElementNotAvailableException){}catch(InvalidOperationException){} } return (Normal:list.ToArray(),Anchor:trayAnchor,Bars:bars.ToArray());
            });
            if(!_disposed && _scanNative?.Invoke()!=false){
                _targets=rects.Normal;_bars=rects.Bars;
                // Keep the last valid tray position through Explorer relayouts and transient UIA misses.
                var anchor=rects.Anchor.IsEmpty?(NetworkAnchor.IsEmpty?FallbackTrayAnchor():NetworkAnchor):rects.Anchor;
                if(NetworkAnchor!=anchor){NetworkAnchor=anchor;NetworkAnchorChanged?.Invoke(anchor);}
                AccessoryRaise?.Invoke();
            }
        }
        catch{}finally{_busy=false;}
    }
    // Hook thread. Ctrl+click keeps the native Windows flyout.
    private bool OnMouse(int message,int x,int y)
    {
        if(_disposed)return false;
        if(message==0x200){
            if(Environment.TickCount64-Volatile.Read(ref _lastScan)>1000){var point=new Point(x,y);foreach(var bar in _bars)if(bar.Contains(point)&&Interlocked.Exchange(ref _hoverScanQueued,1)==0){_dispatcher.BeginInvoke(async()=>{Interlocked.Exchange(ref _hoverScanQueued,0);await RefreshTargets();});break;}}
            return false;
        }
        if(message==0x202&&_swallowUp){_swallowUp=false;return true;}
        if(message==0x202){var point=new Point(x,y);foreach(var bar in _bars)if(bar.Contains(point)){_dispatcher.BeginInvoke(DispatcherPriority.Background,()=>AccessoryRaise?.Invoke());break;}}
        // The accessory button beside quick settings answers on press, here, rather than through its window: the
        // taskbar is topmost too and comes back over the small button whenever it is clicked, which used to hide the
        // button and send its clicks to the taskbar.
        if(message==0x201&&IsDedicatedButton(new Point(x,y))){_swallowUp=true;_dispatcher.BeginInvoke(_toggle);return true;}
        if(message==0x201&&_intercept&&GetAsyncKeyState(0x11)>=0)
        {var point=new Point(x,y);foreach(var target in _targets)if(target.Contains(point)){_swallowUp=true;_dispatcher.BeginInvoke(_toggle);return true;}}
        return false;
    }
    public static string FormatHotkey(ModifierKeys modifiers,Key key)
    {
        string text="";if(modifiers.HasFlag(ModifierKeys.Control))text+="Ctrl+";if(modifiers.HasFlag(ModifierKeys.Alt))text+="Alt+";if(modifiers.HasFlag(ModifierKeys.Shift))text+="Shift+";if(modifiers.HasFlag(ModifierKeys.Windows))text+="Win+";return text+key;
    }
    public static bool TryParseHotkey(string text,out uint modifiers,out uint key)
    {
        modifiers=0;key=0;try{var parts=text.Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);if(parts.Length<2)return false;for(int i=0;i<parts.Length-1;i++)modifiers|=parts[i].ToLowerInvariant() switch{"ctrl"=>2U,"alt"=>1U,"shift"=>4U,"win"=>8U,_=>0U};if((modifiers&11)==0)return false;var parsed=(Key)new KeyConverter().ConvertFromString(parts[^1])!;key=(uint)KeyInterop.VirtualKeyFromKey(parsed);return key>0&&parsed is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin);}catch{return false;}
    }
    private void UpdateHotkey()
    {
        string text=_hotkey?.Invoke()??"Ctrl+Win+A";if(text==_registeredHotkey)return;
        if(!TryParseHotkey(text,out var modifiers,out var key))return;
        UnregisterHotKey(_messages.Handle,0xD0C);HotkeyRegistered=RegisterHotKey(_messages.Handle,0xD0C,modifiers|0x4000,key);_registeredHotkey=text;if(!HotkeyRegistered)_notify?.Invoke(LocalizedText.Get("快捷键 ")+text+LocalizedText.Get(" 已被占用，请在控制中心设置中更换；托盘入口仍可使用。"));
    }
    public void Dispose(){if(_disposed)return;_disposed=true;AccessoryBounds=Rect.Empty;_refresh.Stop();_mouse.Dispose();UnregisterHotKey(_messages.Handle,0xD0C);_messages.Dispose();}
}


