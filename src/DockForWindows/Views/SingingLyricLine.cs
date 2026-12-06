using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal sealed class SingingLyricLine : Control
{
    private sealed class Glyph
    {
        internal Geometry Shape=null!;internal double X,Width;internal BitmapSource? Glow;internal Rect GlowBounds;
        internal readonly MatrixTransform Transform=new();
        internal readonly LinearGradientBrush Ink=new(){MappingMode=BrushMappingMode.Absolute,GradientStops=new(){new(Colors.White,0),new(Color.FromArgb(102,255,255,255),1)}};
    }
    private sealed class Word
    {
        internal LyricWord? Timing;internal double X,Width;internal Glyph[] Glyphs=Array.Empty<Glyph>();internal LyricWordMotion.Parameters Motion;
    }
    private Word[] _words=Array.Empty<Word>();private LyricLine? _line;private string _text="";private double _width,_height,_mediaMs,_lineDuration=1000;private bool _animate;
    private readonly TranslateTransform _origin=new();
    internal string Text=>_text;
    internal double MediaMilliseconds=>_mediaMs;
    internal int CacheBuilds {get;private set;}
    internal SingingLyricLine(){FontSize=14;FontWeight=FontWeights.SemiBold;ClipToBounds=true;IsHitTestVisible=false;MinHeight=28;}
    internal void Update(LyricLine? line,string text,double mediaMs,bool animate,double? lineEndMs=null)
    {
        text=TrimText(text.Replace('\r',' ').Replace('\n',' '),512);bool rebuild=!ReferenceEquals(line,_line)||text!=_text;
        _line=line;_text=text;_mediaMs=mediaMs;_animate=animate;_lineDuration=Math.Max(1000,(line?.End?.TotalMilliseconds??lineEndMs??((line?.At.TotalMilliseconds??0)+1000))-(line?.At.TotalMilliseconds??0));if(rebuild)Rebuild();if(rebuild||line is not null&&animate)InvalidateVisual();
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);if(e.Property==ForegroundProperty)InvalidateVisual();if(e.Property==FontSizeProperty||e.Property==FontFamilyProperty||e.Property==FontWeightProperty||e.Property==FontStyleProperty||e.Property==FontStretchProperty||e.Property==FlowDirectionProperty){if(_words is not null)Rebuild();InvalidateMeasure();}
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi){base.OnDpiChanged(oldDpi,newDpi);Rebuild();InvalidateMeasure();}
    private static string TrimText(string text,int limit){if(text.Length<=limit)return text;var indices=StringInfo.ParseCombiningCharacters(text);int end=Array.BinarySearch(indices,limit);if(end<0)end=~end-1;return text[..indices[Math.Max(0,end)]];}
    private FormattedText Format(string text)=>new(text,CultureInfo.CurrentUICulture,FlowDirection,new Typeface(FontFamily,FontStyle,FontWeight,FontStretch),FontSize,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private void Rebuild()
    {
        CacheBuilds++;_width=0;_height=FontSize;var words=new List<Word>();var timing=_line?.Words;
        if(timing is {Count:>0}){
            int left=512;for(int i=0;i<timing.Count&&i<256&&left>0;i++){
                var source=timing[i];string text=TrimText(source.Text.Replace('\r',' ').Replace('\n',' '),left);left-=text.Length;if(text.Length==0)continue;
                bool cjk=false;foreach(char c in text)if(c is >= '\u3400' and <= '\u9fff' or >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af'){cjk=true;break;}
                bool emphasis=(source.End-source.Start).TotalMilliseconds>=1000&&(cjk||text.Trim().Length is >=2 and <=7);
                var word=new Word{Timing=source,X=_width,Motion=LyricWordMotion.Parameters.Create((source.End-source.Start).TotalMilliseconds,emphasis,i==timing.Count-1)};var glyphs=new List<Glyph>();
                if(emphasis){string voiced=text.Trim();double x=Format(text[..(text.Length-text.TrimStart().Length)]).WidthIncludingTrailingWhitespace;var indices=StringInfo.ParseCombiningCharacters(voiced);for(int j=0;j<indices.Length;j++){var glyph=MakeGlyph(voiced[indices[j]..(j+1<indices.Length?indices[j+1]:voiced.Length)],x,word.Motion.Blur);glyphs.Add(glyph);x+=glyph.Width;}word.Width=Format(text).WidthIncludingTrailingWhitespace;}
                else{var glyph=MakeGlyph(text,0,0);glyphs.Add(glyph);word.Width=glyph.Width;}
                word.Glyphs=glyphs.ToArray();words.Add(word);_width+=word.Width;
            }
        }else if(_text.Length>0){var glyph=MakeGlyph(_text,0,0);words.Add(new(){Width=glyph.Width,Glyphs=new[]{glyph}});_width=glyph.Width;}
        _words=words.ToArray();InvalidateMeasure();
    }
    private Glyph MakeGlyph(string text,double x,double blur)
    {
        var formatted=Format(text);_height=Math.Max(_height,formatted.Height);var shape=formatted.BuildGeometry(new Point());shape.Freeze();var glyph=new Glyph{Shape=shape,X=x,Width=formatted.WidthIncludingTrailingWhitespace};
        if(blur>0&&!shape.Bounds.IsEmpty&&shape.Bounds.Width>0){
            double radius=Math.Min(.3,blur*.3)*FontSize,pad=Math.Ceiling(radius*3+2);var bounds=shape.Bounds;
            double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip,w=bounds.Width+2*pad,h=bounds.Height+2*pad;
            int pw=Math.Max(1,(int)Math.Ceiling(w*dpi)),ph=Math.Max(1,(int)Math.Ceiling(h*dpi));var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){dc.PushTransform(new TranslateTransform(pad-bounds.X,pad-bounds.Y));dc.DrawGeometry(Brushes.White,null,shape);dc.Pop();}
            var raster=new RenderTargetBitmap(pw,ph,96*dpi,96*dpi,PixelFormats.Pbgra32);raster.Render(visual);
            glyph.Glow=BlurAlpha(raster,radius*dpi*.5);glyph.GlowBounds=new Rect(bounds.X-pad,bounds.Y-pad,w,h);
        }
        return glyph;
    }
    // Cache one Gaussian alpha image at line construction, avoiding a live per-character Effect surface.
    private static BitmapSource BlurAlpha(BitmapSource source,double sigma)
    {
        int w=source.PixelWidth,h=source.PixelHeight,stride=w*4;var pixels=new byte[stride*h];source.CopyPixels(pixels,stride,0);
        sigma=Math.Max(.1,sigma);int r=(int)Math.Ceiling(sigma*3);var weights=new double[r*2+1];double total=0;
        for(int i=-r;i<=r;i++){double value=Math.Exp(-i*i/(2*sigma*sigma));weights[i+r]=value;total+=value;}for(int i=0;i<weights.Length;i++)weights[i]/=total;
        var pass=new double[w*h];for(int y=0;y<h;y++)for(int x=0;x<w;x++){double value=0;for(int k=-r;k<=r;k++)if(x+k>=0&&x+k<w)value+=pixels[y*stride+(x+k)*4+3]*weights[k+r];pass[y*w+x]=value;}
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){double value=0;for(int k=-r;k<=r;k++)if(y+k>=0&&y+k<h)value+=pass[(y+k)*w+x]*weights[k+r];int at=y*stride+x*4;byte a=(byte)Math.Clamp(Math.Round(value),0,255);pixels[at]=pixels[at+1]=pixels[at+2]=pixels[at+3]=a;}
        var result=BitmapSource.Create(w,h,source.DpiX,source.DpiY,PixelFormats.Pbgra32,null,pixels,stride);result.Freeze();return result;
    }
    // Continuous reveal frontier: pauses hold position; leading/trailing half-fades follow the reference mask timeline.
    private double Frontier(double fade)
    {
        double cursor=-1.5*fade;for(int i=0;i<_words.Length;i++){var word=_words[i];if(word.Timing is not {} timing)continue;double p=Math.Clamp((_mediaMs-timing.Start.TotalMilliseconds)/Math.Max(1,(timing.End-timing.Start).TotalMilliseconds),0,1);cursor+=(word.Width+(i==0?1.5*fade:0)+(i==_words.Length-1?.5*fade:0))*p;}return cursor;
    }
    protected override Size MeasureOverride(Size available)=>new(Math.Min(double.IsFinite(available.Width)?available.Width:_width,_width),36);
    protected override void OnRender(DrawingContext dc)
    {
        bool lineMotion=_line is not null&&_animate&&!SystemParameters.HighContrast;bool dynamic=_line?.Words.Count>0&&lineMotion;double fade=_height*.5,frontier=Frontier(fade),focus=dynamic?Math.Clamp(frontier,0,_width):0;
        _origin.X=_width<=ActualWidth?(ActualWidth-_width)/2:-Math.Clamp(focus-ActualWidth*.5,0,Math.Max(0,_width-ActualWidth));_origin.Y=(ActualHeight-_height)/2;dc.PushTransform(_origin);Color color=(Foreground as SolidColorBrush)?.Color??Colors.White;
        foreach(var word in _words){bool timed=dynamic&&word.Timing is not null;
            for(int j=0;j<word.Glyphs.Length;j++){
                var glyph=word.Glyphs[j];var pose=timed?LyricWordMotion.At(word.Motion,_mediaMs-word.Timing!.Start.TotalMilliseconds,j,word.Glyphs.Length):lineMotion&&_line?.Words.Count==0?LyricWordMotion.At(LyricWordMotion.Parameters.Create(_lineDuration,false,false),_mediaMs-_line.At.TotalMilliseconds):new LyricWordMotion.Pose(0,0,1,0);
                double centerX=glyph.Width/2,centerY=_height/2;glyph.Transform.Matrix=new Matrix(pose.Scale,0,0,pose.Scale,word.X+glyph.X+pose.X*FontSize+centerX*(1-pose.Scale),pose.Y*FontSize+centerY*(1-pose.Scale));dc.PushTransform(glyph.Transform);
                if(pose.Glow>0&&glyph.Glow is not null){dc.PushOpacity(pose.Glow);dc.DrawImage(glyph.Glow,glyph.GlowBounds);dc.Pop();}
                Brush ink=Foreground;if(timed){glyph.Ink.GradientStops[0].Color=color;glyph.Ink.GradientStops[1].Color=Color.FromArgb((byte)Math.Round(color.A*.4),color.R,color.G,color.B);double center=frontier-word.X-glyph.X;glyph.Ink.StartPoint=new(center-fade/2,0);glyph.Ink.EndPoint=new(center+fade/2,0);ink=glyph.Ink;}
                dc.DrawGeometry(ink,null,glyph.Shape);dc.Pop();
            }
        }dc.Pop();
    }
}
