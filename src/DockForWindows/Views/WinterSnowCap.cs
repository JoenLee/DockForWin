using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using DockForWindows.Models;

namespace DockForWindows.Views;

internal sealed class WinterSnowCap : FrameworkElement
{
    internal static readonly HashSet<WinterSnowCap> Active=new();
    internal readonly FrameworkElement Target;
    internal readonly SnowLedge Snow=new();
    private Geometry? _geometry;
    private Rect _bounds=Rect.Empty;
    internal WinterSnowCap(FrameworkElement target)
    {
        Target=target;IsHitTestVisible=false;
        Loaded+=(_,_)=>Active.Add(this);
        Unloaded+=(_,_)=>{Active.Remove(this);Snow.Clear();};
    }
    internal void Refresh(){if(Snow.Dirty){_geometry=null;Snow.Dirty=false;InvalidateVisual();}}
    internal static StreamGeometry Shape(SnowLedge snow,double x,double y,double width)
    {
        var shape=new StreamGeometry();
        using(var c=shape.Open()){
            c.BeginFigure(new Point(x,y),true,true);
            // Horizontal tangents join rounded mounds without angular peaks or a painted baseline.
            for(int i=1;i<snow.Heights.Length;i++){
                double t=i/(double)(snow.Heights.Length-1),previous=(i-1)/(double)(snow.Heights.Length-1);
                double a=x+previous*width,b=x+t*width,mid=(a+b)/2;
                double h=snow.HeightAt(t),old=snow.HeightAt(previous);
                c.BezierTo(new Point(mid,y-old),new Point(mid,y-h),new Point(b,y-h),true,false);
            }
            for(int i=snow.Heights.Length-2;i>=0;i--){
                double t=i/(double)(snow.Heights.Length-1);
                c.LineTo(new Point(x+t*width,y+Math.Min(1.2,snow.HeightAt(t)*.18)),true,false);
            }
        }
        shape.Freeze();return shape;
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(Snow.Total<.01||!Target.IsVisible||Target.ActualWidth<5)return;
        var bounds=Target.TransformToVisual(this).TransformBounds(new Rect(Target.RenderSize));
        if(_geometry==null||Snow.Dirty||bounds!=_bounds){_bounds=bounds;_geometry=Shape(Snow,bounds.X+5,bounds.Y,Math.Max(1,bounds.Width-10));Snow.Dirty=false;}
        dc.DrawGeometry(Brushes.AliceBlue,null,_geometry);
    }
}
