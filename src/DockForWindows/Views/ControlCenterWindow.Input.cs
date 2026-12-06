using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DockForWindows.Services;

namespace DockForWindows.Views;
public sealed partial class ControlCenterWindow
{
    private OutsideClickWatcher? _outsideClick;
    [StructLayout(LayoutKind.Sequential)]private struct ClickPoint{public int X,Y;}
    [DllImport("user32.dll")]private static extern nint WindowFromPoint(ClickPoint point);
    [DllImport("user32.dll")]private static extern nint GetAncestor(nint window,uint flags);
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    private uint? _handledBlankStamp;
    private void BlankClick(uint timestamp)
    {
        if(_handledBlankStamp==timestamp)return;
        _handledBlankStamp=timestamp;_returnPress=false;
        if(Mouse.Captured==this)ReleaseMouseCapture();
        if(_detailVisible&&!_dismissRequested)BackDetails();else Dismiss();
    }
    private void WatchOutsideClicks()
    {
        LostMouseCapture+=(_,_)=>{if(!IsMouseCaptured)_returnPress=false;};
        Deactivated+=(_,_)=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal,()=>{
            if(_outsideClick?.Active==true||!DismissOnDeactivate||!_ready||_closing||_systemDialog||_resizing||_drag is not null)return;
            var pointer=System.Windows.Forms.Cursor.Position;if(ControlCenterEntryService.IsDedicatedButton(new Point(pointer.X,pointer.Y)))return;
            nint own=new WindowInteropHelper(this).Handle,foreground=NativeMethods.GetForegroundWindow();
            if(foreground!=own&&NativeMethods.GetWindow(foreground,4)!=own){if(_detailVisible)BackDetails();else Dismiss();}
        });
        _outsideClick??=new OutsideClickWatcher(Dispatcher,(point,timestamp)=>{
            if(!DismissOnDeactivate||!_ready||_closing||_systemDialog||_resizing||_drag is not null)return;
            if(ControlCenterEntryService.IsDedicatedButton(point))return;
            nint own=new WindowInteropHelper(this).Handle,hit=GetAncestor(WindowFromPoint(new ClickPoint{X=(int)point.X,Y=(int)point.Y}),2);
            if(hit==own){if(!InsidePresentedPanel(point))BlankClick(timestamp);return;}
            if(hit!=own&&NativeMethods.GetWindow(hit,4)==own)return;
            // One native press returns one level, including when stale capture redirects WPF input.
            BlankClick(timestamp);
        });
    }
    private bool InsidePresentedPanel(Point screen)
    {
        bool Hit(DockSurface surface){if(!surface.IsVisible||surface.ActualWidth<=0||surface.ActualHeight<=0)return false;return DockSurface.CreateGeometry(surface.RenderSize,surface.Radius,0,surface.CornerExponent).FillContains(surface.PointFromScreen(screen));}
        if(_detailVisible&&Hit(_detailSurface))return true;
        if(_navigationStarted>=0&&_navigationGlass is not null&&Hit(_navigationGlass))return true;
        if(_cards.Opacity>.001)foreach(var card in _modules)if(Hit(card.Surface))return true;
        var heading=(FrameworkElement)_root.Children[0];return heading.IsVisible&&new Rect(heading.RenderSize).Contains(heading.PointFromScreen(screen));
    }
    private bool DetailControlAt(Point screen)
    {
        var hit=InputHitTest(PointFromScreen(screen)) as DependencyObject;if(hit is not null&&_details.IsAncestorOf(hit)&&InInteractive(hit))return true;
        foreach(var element in VisualDescendants<FrameworkElement>(_details))if(element.IsVisible&&element is ButtonBase or Slider or ControlCenterToggle or Thumb&&new Rect(element.RenderSize).Contains(element.PointFromScreen(screen)))return true;return false;
    }
    private bool _returnPress;
    private void ReturnFromBackdrop(uint timestamp)
    {
        BlankClick(timestamp);
        if((GetAsyncKeyState(1)&0x8000)!=0&&!_dismissRequested){_returnPress=true;CaptureMouse();}
    }
    private void HandleCenterDown(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Left)return;
        if(_handledBlankStamp==unchecked((uint)e.Timestamp)){e.Handled=true;return;}
        var source=e.OriginalSource as DependencyObject;
        bool detailControl=_detailVisible&&DetailControlAt(PointToScreen(e.GetPosition(this)));
        if(_detailVisible&&!detailControl){ReturnFromBackdrop(unchecked((uint)e.Timestamp));e.Handled=true;return;}
        if(_transitioning&&!_detailVisible){_returnPress=true;CaptureMouse();e.Handled=true;return;}
        if(_detailVisible&&detailControl){return;}BackgroundPress(PointToScreen(e.GetPosition(this)));
    }
    private void HandleCenterUp(object sender,MouseButtonEventArgs e)
    {
        if(!_returnPress)return;e.Handled=true;_returnPress=false;
        if(Mouse.Captured==this)ReleaseMouseCapture();
    }
}
