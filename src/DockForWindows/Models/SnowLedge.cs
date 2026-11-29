using System;
using System.Collections.Generic;

namespace DockForWindows.Models;

// A bounded height map, shared by native widget/Dock caps and external window ledges.
internal sealed class SnowLedge
{
    internal readonly double[] Heights=new double[96];
    private readonly double[] _capacity=new double[96];
    internal SnowLedge()
    {
        double phase=Random.Shared.NextDouble()*Math.PI*2;
        for(int i=0;i<_capacity.Length;i++){
            double t=i/(double)(_capacity.Length-1);
            _capacity[i]=9+3*Math.Sin(t*19+phase)+2*Math.Sin(t*37-phase)+Math.Sin(t*73+phase);
        }
    }
    internal double Width {get;set;}
    internal bool Dirty=true;
    internal double Total {get;private set;}
    internal bool Deposit(double fraction,double amount=1)
    {
        if(!double.IsFinite(fraction)||fraction<0||fraction>1||!double.IsFinite(amount)||amount<=0)return false;
        int center=(int)Math.Round(fraction*(Heights.Length-1));
        for(int i=Math.Max(0,center-3);i<=Math.Min(Heights.Length-1,center+3);i++){
            double old=Heights[i];Heights[i]=Math.Min(_capacity[i],old+amount*Math.Exp(-Math.Pow((i-center)/2.5,2)));Total+=Heights[i]-old;
        }
        Dirty=true;return true;
    }
    internal double HeightAt(double fraction)
    {
        double position=Math.Clamp(fraction,0,1)*(Heights.Length-1);int i=(int)position;
        double h=Heights[i]+(Heights[Math.Min(i+1,Heights.Length-1)]-Heights[i])*(position-i);
        double edge=Math.Clamp(Math.Min(fraction,1-fraction)*14,0,1);
        return h*edge*edge*(3-2*edge);
    }
    internal void Remove(double fraction,double radius)
    {
        for(int i=0;i<Heights.Length;i++){
            double distance=Math.Abs(i/(double)(Heights.Length-1)-fraction)/Math.Max(.001,radius);
            if(distance>=1)continue;
            double old=Heights[i];Heights[i]*=distance*distance*(3-2*distance);Total-=old-Heights[i];
        }
        Dirty=true;
    }
    internal void Dislodge(double strength)
    {
        strength=Math.Clamp(strength,0,1);Total=0;
        for(int i=0;i<Heights.Length;i++){Heights[i]*=1-strength;Total+=Heights[i];}
        Dirty=true;
    }
    internal void Clear(){if(Total==0)return;Array.Clear(Heights);Total=0;Dirty=true;}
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
