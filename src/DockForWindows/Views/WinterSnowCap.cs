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
    internal static readonly Brush Ink=CreateInk();
    private static Brush CreateInk()
    {
        var ink=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        ink.GradientStops.Add(new GradientStop(Color.FromRgb(250,253,255),0));
        ink.GradientStops.Add(new GradientStop(Color.FromRgb(246,251,254),.58));
        ink.GradientStops.Add(new GradientStop(Color.FromArgb(150,229,240,247),.88));
        ink.GradientStops.Add(new GradientStop(Color.FromArgb(0,229,240,247),1));ink.Freeze();return ink;
    }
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
        snow.Width=width;
        double Slope(int i){
            if(i<=0||i>=95)return 0;
            double a=snow.HeightAt(i/95d)-snow.HeightAt((i-1)/95d),b=snow.HeightAt((i+1)/95d)-snow.HeightAt(i/95d);
            return a*b<=0?0:2*a*b/(a+b);
        }
        using(var c=shape.Open()){
            c.BeginFigure(new Point(x,y),true,true);
            // Continuous tangents keep broad mounds smooth; the contact edge fades instead of painting a lip.
            for(int i=1;i<snow.Heights.Length;i++){
                double t=i/(double)(snow.Heights.Length-1),previous=(i-1)/(double)(snow.Heights.Length-1);
                double a=x+previous*width,b=x+t*width,third=(b-a)/3;
                double h=snow.HeightAt(t),old=snow.HeightAt(previous);
                c.BezierTo(new Point(a+third,y-old-Slope(i-1)/3),new Point(b-third,y-h+Slope(i)/3),new Point(b,y-h),true,false);
            }
        }
        shape.Freeze();return shape;
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(Snow.Total<.01||!Target.IsVisible||Target.ActualWidth<5)return;
        var bounds=Target.TransformToVisual(this).TransformBounds(new Rect(Target.RenderSize));
        if(_geometry==null||Snow.Dirty||bounds!=_bounds){_bounds=bounds;_geometry=Shape(Snow,bounds.X+5,bounds.Y,Math.Max(1,bounds.Width-10));Snow.Dirty=false;}
        dc.DrawGeometry(Ink,null,_geometry);
    }
}
