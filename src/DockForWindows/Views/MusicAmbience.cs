using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DockForWindows.Views;

internal static class MusicArtwork
{
    internal static Color Emission(Color color){double low=Math.Min(color.R,Math.Min(color.G,color.B)),high=Math.Max(color.R,Math.Max(color.G,color.B));if(high<1)return color;double floor=high-low>10?low*.75:0,scale=255/(high-floor);return Color.FromRgb((byte)Math.Clamp(Math.Round((color.R-floor)*scale),0,255),(byte)Math.Clamp(Math.Round((color.G-floor)*scale),0,255),(byte)Math.Clamp(Math.Round((color.B-floor)*scale),0,255));}
    internal static (BitmapSource? Image,Color[] Colors) Decode(byte[]? bytes)
    {
        var fallback=new[]{Color.FromRgb(30,96,116),Color.FromRgb(64,81,143),Color.FromRgb(111,64,126)};if(bytes is not {Length:>0})return (null,fallback);
        using var input=new MemoryStream(bytes);var header=BitmapDecoder.Create(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];int width=header.PixelWidth,height=header.PixelHeight;input.Position=0;
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;if(width>=height)image.DecodePixelWidth=128;else image.DecodePixelHeight=128;image.StreamSource=input;image.EndInit();image.Freeze();var converted=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);converted.Freeze();int stride=converted.PixelWidth*4;var pixels=new byte[stride*converted.PixelHeight];converted.CopyPixels(pixels,stride,0);
        var weights=new double[512];var red=new double[512];var green=new double[512];var blue=new double[512];var counts=new int[512];
        for(int y=0;y<converted.PixelHeight;y+=3)for(int x=0;x<converted.PixelWidth;x+=3){int p=y*stride+x*4;if(pixels[p+3]<64)continue;int r=pixels[p+2],g=pixels[p+1],b=pixels[p],key=(r>>5)*64+(g>>5)*8+(b>>5);weights[key]+=.3+(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b)))/255d;red[key]+=r;green[key]+=g;blue[key]+=b;counts[key]++;}
        var colors=new System.Collections.Generic.List<Color>();foreach(int index in Enumerable.Range(0,512).OrderByDescending(i=>weights[i])){if(counts[index]==0)break;var color=Color.FromRgb((byte)(red[index]/counts[index]),(byte)(green[index]/counts[index]),(byte)(blue[index]/counts[index]));if(colors.All(c=>Math.Abs(c.R-color.R)+Math.Abs(c.G-color.G)+Math.Abs(c.B-color.B)>85))colors.Add(color);if(colors.Count==3)break;}
        if(colors.Count==0)return (image,fallback);while(colors.Count<3)colors.Add(colors[0]);return (image,colors.ToArray());
    }
}
internal sealed class MusicAmbience : FrameworkElement
{
    private readonly SolidColorBrush _base=new(Color.FromArgb(96,0,0,0));private readonly RadialGradientBrush[] _glow={new(),new(),new()};
    internal MusicAmbience(){IsHitTestVisible=false;SetPalette(new[]{Color.FromRgb(30,96,116),Color.FromRgb(64,81,143),Color.FromRgb(111,64,126)});}
    internal void SetPalette(Color[] colors)
    {
        for(int i=0;i<3;i++){_glow[i].RadiusX=.75;_glow[i].RadiusY=1.25;_glow[i].GradientStops.Clear();var c=colors[i];_glow[i].GradientStops.Add(new GradientStop(Color.FromArgb(30,c.R,c.G,c.B),0));_glow[i].GradientStops.Add(new GradientStop(Color.FromArgb(0,c.R,c.G,c.B),1));}Tick(0,0);
    }
    internal void Tick(double time,double energy){for(int i=0;i<3;i++){_glow[i].Center=_glow[i].GradientOrigin=new Point(.5+.4*Math.Sin(time*.25+i*2.1),.5+.35*Math.Cos(time*.31+i*1.7));_glow[i].Opacity=.7+energy*.3;}InvalidateVisual();}
    protected override void OnRender(DrawingContext dc){var rect=new Rect(RenderSize);dc.DrawRectangle(_base,null,rect);foreach(var brush in _glow)dc.DrawRectangle(brush,null,rect);}
}
