using System;

namespace DockForWindows.Views;

// Native media-time evaluation. Reference revision and equations: docs/AMLL-Lyrics.md.
internal static class LyricWordMotion
{
    internal readonly record struct Pose(double Y,double X,double Scale,double Glow);
    private static readonly double[] EaseOut=Curve(1024,x=>Bezier(x,0,0,.58,1));
    private static readonly double[] Emphasis=Curve(32,x=>x<.5?Bezier(x*2,.2,.4,.58,1):1-Bezier((x-.5)*2,.3,0,.58,1));
    private static readonly double[] Float=Curve(32,x=>-(Math.Sin(x*Math.PI)*.05+x*.05));
    internal readonly record struct Parameters(double Duration,double Amount,double Blur,bool Emphasized)
    {
        internal static Parameters Create(double duration,bool emphasize,bool last)
        {
            double d=Math.Max(1000,duration),amount=d/2000,blur=d/3000;
            amount=(amount>1?Math.Sqrt(amount):amount*amount*amount)*.6;
            blur=(blur>1?Math.Sqrt(blur):blur*blur*blur)*.5;
            if(last){amount*=1.6;blur*=1.5;}
            return new(last&&emphasize?d*1.2:d,Math.Min(1.2,amount),Math.Min(.8,blur),emphasize);
        }
    }
    internal static Pose At(Parameters p,double elapsed,int character=0,int count=1)
    {
        if(!p.Emphasized)return new(-.05*Sample(EaseOut,elapsed/p.Duration),0,1,0);
        double t=elapsed-p.Duration/2.5/Math.Max(1,count)*character;
        double weight=Sample(Emphasis,t/p.Duration),scale=1+weight*.1*p.Amount;
        return new(Sample(Float,t/(p.Duration*1.4))-weight*.025*p.Amount*scale,
            -weight*.03*p.Amount*(count/2d-character)*scale,scale,weight*p.Blur);
    }
    internal static double Bezier(double x,double x1,double y1,double x2,double y2)
    {
        x=Math.Clamp(x,0,1);double lo=0,hi=1,t=x;
        static double B(double t,double a,double b)=>3*(1-t)*(1-t)*t*a+3*(1-t)*t*t*b+t*t*t;
        for(int i=0;i<24;i++){double value=B(t,x1,x2);if(Math.Abs(value-x)<1e-8)break;if(value<x)lo=t;else hi=t;t=(lo+hi)/2;}
        return B(t,y1,y2);
    }
    private static double[] Curve(int count,Func<double,double> evaluate){var values=new double[count+1];for(int i=1;i<=count;i++)values[i]=evaluate(i/(double)count);return values;}
    private static double Sample(double[] samples,double phase){double x=Math.Clamp(phase,0,1)*(samples.Length-1);int i=(int)x;return i>=samples.Length-1?samples[^1]:samples[i]+(samples[i+1]-samples[i])*(x-i);}
}
