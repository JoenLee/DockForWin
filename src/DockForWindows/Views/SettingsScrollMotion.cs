using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DockForWindows.Views;

internal static class SettingsScrollMotion
{
    private sealed class State
    {
        internal required ListScrollMotion Motion;
        internal required TranslateTransform Overscroll;
        internal double TopInset;
        internal bool FadeEdges;
    }
    private static readonly ConditionalWeakTable<ScrollViewer,State> States=new();
    internal static void Attach(ScrollViewer viewer,Func<bool> enabled,double topInset=0,bool fadeEdges=true)
    {
        if(States.TryGetValue(viewer,out var existing)){existing.TopInset=topInset;UpdateViewport(viewer,existing);return;}
        var shift=new TranslateTransform();var state=new State{Motion=new ListScrollMotion(viewer,shift),Overscroll=shift,TopInset=topInset,FadeEdges=fadeEdges};States.Add(viewer,state);viewer.ClipToBounds=true;
        viewer.PreviewMouseWheel+=(_,e)=>{
            if(e.Handled||e.Delta==0)return;
            for(DependencyObject? child=e.OriginalSource as DependencyObject;child is not null&&child!=viewer;child=child is FrameworkContentElement content?content.Parent:VisualTreeHelper.GetParent(child))
                if(child is ComboBox||child is TextBox {AcceptsReturn:true}||child is ScrollViewer)return;
            if(viewer.ScrollableHeight<=0)return;
            if(enabled())state.Motion.Scroll(e.Delta);else {state.Motion.Stop();viewer.ScrollToVerticalOffset(viewer.VerticalOffset-e.Delta*.65);}
            e.Handled=true;
        };
        viewer.PreviewMouseDown+=(_,_)=>state.Motion.Stop();viewer.PreviewKeyDown+=(_,_)=>state.Motion.Stop();
        viewer.Loaded+=(_,_)=>UpdateViewport(viewer,state);
        viewer.SizeChanged+=(_,_)=>{state.Motion.Stop();UpdateViewport(viewer,state);};
        viewer.IsVisibleChanged+=(_,_)=>{if(!viewer.IsVisible)state.Motion.Stop();else UpdateViewport(viewer,state);};viewer.Unloaded+=(_,_)=>state.Motion.Stop();
        if(viewer.IsLoaded)UpdateViewport(viewer,state);
    }
    private static void UpdateViewport(ScrollViewer viewer,State state)
    {
        viewer.ApplyTemplate();
        if(viewer.Template?.FindName("PART_ScrollContentPresenter",viewer) is not ScrollContentPresenter presenter)return;
        presenter.RenderTransform=state.Overscroll;presenter.ClipToBounds=true;
        if(!state.FadeEdges)return;
        double h=presenter.ActualHeight;if(h<=1)return;
        double start=Math.Clamp(state.TopInset/h,0,.9),fade=Math.Min(18/h,(1-start)/3);
        var mask=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,h),MappingMode=BrushMappingMode.Absolute};
        mask.GradientStops.Add(new GradientStop(Colors.Transparent,start));mask.GradientStops.Add(new GradientStop(Colors.Black,start+fade));
        mask.GradientStops.Add(new GradientStop(Colors.Black,1-fade));mask.GradientStops.Add(new GradientStop(Colors.Transparent,1));mask.Freeze();presenter.OpacityMask=mask;
    }
}
