using System;
using System.Collections.Generic;

namespace DockForWindows.Models;

// A bounded height map, shared by native widget/Dock caps and external window ledges.
internal sealed class SnowLedge
{
    internal readonly double[] Heights=new double[96];
    private readonly double[] _capacity=new double[96];
    private readonly double[] _surface=new double[96];
    private bool _profileDirty=true;
    private double _width=240;
    private readonly double _phase=Random.Shared.NextDouble()*Math.PI*2;
    internal SnowLedge()
    {
        UpdateCapacity();
    }
    private void UpdateCapacity()
    {
        for(int i=0;i<_capacity.Length;i++){
            double x=i/(double)(_capacity.Length-1)*_width;
            double a=(1+Math.Sin(x/34+_phase))/2,b=(1+Math.Sin(x/17.5-_phase))/2;
            _capacity[i]=.15+5.5*a*a+1.2*b*b*b;
        }
    }
    internal double Width {get=>_width;set{if(double.IsFinite(value)&&value>0&&Math.Abs(value-_width)>.01){_width=value;UpdateCapacity();_profileDirty=Dirty=true;}}}
    internal bool Dirty=true;
    internal double Total {get;private set;}
    internal bool Deposit(double fraction,double amount=1)
    {
        if(!double.IsFinite(fraction)||fraction<0||fraction>1||!double.IsFinite(amount)||amount<=0)return false;
        int center=(int)Math.Round(fraction*(Heights.Length-1));
        for(int i=Math.Max(0,center-3);i<=Math.Min(Heights.Length-1,center+3);i++){
            double old=Heights[i];Heights[i]=Math.Min(_capacity[i],old+amount*Math.Exp(-Math.Pow((i-center)/2.5,2)));Total+=Heights[i]-old;
        }
        _profileDirty=Dirty=true;return true;
    }
    internal double HeightAt(double fraction)
    {
        if(!double.IsFinite(fraction))return 0;
        if(_profileDirty){
            // Smooth in the shared collision/drawing profile and bound slope in physical DIP, not column indices.
            int radius=Math.Clamp((int)Math.Ceiling(10/(_width/95)),1,6);
            for(int j=0;j<_surface.Length;j++){
                double sum=0;
                for(int k=-radius;k<=radius;k++)sum+=Heights[Math.Clamp(j+k,0,Heights.Length-1)]*(radius+1-Math.Abs(k));
                double edge=Math.Clamp(Math.Min(j,95-j)/95d*_width/Math.Min(36,_width*.25),0,1);
                _surface[j]=sum/((radius+1)*(radius+1))*edge*edge*(3-2*edge);
            }
            double step=_width/95*.14;
            for(int j=1;j<_surface.Length;j++)_surface[j]=Math.Min(_surface[j],_surface[j-1]+step);
            for(int j=_surface.Length-2;j>=0;j--)_surface[j]=Math.Min(_surface[j],_surface[j+1]+step);
            _profileDirty=false;
        }
        double position=Math.Clamp(fraction,0,1)*(Heights.Length-1);int i=(int)position;
        return _surface[i]+(_surface[Math.Min(i+1,Heights.Length-1)]-_surface[i])*(position-i);
    }
    internal void Remove(double fraction,double radius)
    {
        for(int i=0;i<Heights.Length;i++){
            double distance=Math.Abs(i/(double)(Heights.Length-1)-fraction)/Math.Max(.001,radius);
            if(distance>=1)continue;
            double old=Heights[i];Heights[i]*=distance*distance*(3-2*distance);Total-=old-Heights[i];
        }
        _profileDirty=Dirty=true;
    }
    internal void Dislodge(double strength)
    {
        strength=Math.Clamp(strength,0,1);Total=0;
        for(int i=0;i<Heights.Length;i++){Heights[i]*=1-strength;Total+=Heights[i];}
        _profileDirty=Dirty=true;
    }
    internal void Clear(){if(Total==0)return;Array.Clear(Heights);Total=0;_profileDirty=Dirty=true;}
}

// Smoothed velocity rejects pixel rounding while acceleration controls how much snow breaks free.
internal sealed class SnowMotion
{
    private double _x,_y,_time,_vx,_vy;
    private bool _ready;
    internal double Observe(double x,double y,double now)
    {
        if(!_ready){_ready=true;_x=x;_y=y;_time=now;return 0;}
        double dt=now-_time;if(dt<1d/120)return 0;
        double blend=1-Math.Exp(-dt/.045);
        double vx=_vx+((x-_x)/dt-_vx)*blend,vy=_vy+((y-_y)/dt-_vy)*blend;
        double acceleration=Math.Sqrt(Math.Pow(vx-_vx,2)+Math.Pow(vy-_vy,2))/dt;
        double speed=Math.Max(Math.Sqrt(vx*vx+vy*vy),Math.Sqrt(_vx*_vx+_vy*_vy));
        _x=x;_y=y;_time=now;_vx=vx;_vy=vy;
        return speed<160?0:Math.Clamp((acceleration-2200)/10000,0,.65);
    }
}
