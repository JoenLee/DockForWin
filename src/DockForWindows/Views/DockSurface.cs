using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;

namespace DockForWindows.Views;

// Continuous-curvature corners, capped at a capsule rather than an ellipse.
public sealed class DockSurface : FrameworkElement
{
    // The part of the shared capture this plate reads: under the plate plus the frost kernel's reach, at one capture
    // pixel per device pixel. Drawing the whole capture and clipping it to the plate made every plate's effects, and
    // its cache, as large as the capture itself (about 0.9 MP per plate in the control center).
    private readonly ImageBrush _backdropBrush = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
    private readonly Border _backdropImage = new() { IsHitTestVisible = false };
    private readonly Grid _backdropHost = new() { ClipToBounds = true, IsHitTestVisible = false };
    private readonly BlurEffect _frost = new() { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
    private readonly SurfaceOverlay _overlay;
    private readonly TintLayer _tintLayer;
    private Brush? _musicLight;private Rect _musicLightBounds;private double _musicLightAmount;
    private readonly RadialGradientBrush _musicFalloff=new(){GradientStops=new GradientStopCollection{new(Colors.White,0),new(Color.FromArgb(130,255,255,255),.45),new(Colors.Transparent,1)},RadiusX=.65,RadiusY=.65};
    internal void SetMusicLight(Brush? light,Rect bounds,double amount){if(ReferenceEquals(light,_musicLight)&&bounds==_musicLightBounds&&Math.Abs(amount-_musicLightAmount)<.001)return;_musicLight=light;_musicLightBounds=bounds;_musicLightAmount=amount;_tintLayer.InvalidateVisual();}
    // Colour cast laid through the glass ("色调"): transparent means none. Drawn between the refracted backdrop
    // and the light, at low alpha, so it reads as tinted glass rather than paint.
    public Color GlassTintColor { get; set; } = Colors.Transparent;
    private readonly BackdropViewport _frostClip=new();private bool _constrainFrost;
    public bool ConstrainFrostToOutline
    {
        get=>_constrainFrost;
        set{if(value==_constrainFrost)return;
            if(value){RemoveVisualChild(_backdropHost);_frostClip.Attach(_backdropHost);AddVisualChild(_frostClip);}
            else{RemoveVisualChild(_frostClip);_frostClip.Detach();AddVisualChild(_backdropHost);}
            _constrainFrost=value;InvalidateMeasure();InvalidateVisual();}
    }
    // This viewport clips after blur and never repositions the manually mapped capture layer.
    private sealed class BackdropViewport:FrameworkElement
    {
        private Visual? _child;
        public BackdropViewport(){IsHitTestVisible=false;}
        public void Attach(Visual child){_child=child;AddVisualChild(child);}
        public void Detach(){if(_child is not null)RemoveVisualChild(_child);_child=null;}
        protected override int VisualChildrenCount=>_child is null?0:1;
        protected override Visual GetVisualChild(int index)=>index==0&&_child is not null?_child:throw new ArgumentOutOfRangeException(nameof(index));
    }
    private readonly LiquidGlassEffect? _refraction;
    private readonly LiquidGlassEffect? _lighting;
    internal void UseControlCenterLighting()=>_lighting?.SetControlCenterLighting(true);
    // Control-center plates (outline-constrained frost, control-center lighting) are drawn in one effect
    // (Shaders/LiquidGlass.Fused.hlsl) while WPF's Gaussian kernel for their frost fits that shader; the result
    // matches the refraction -> frost -> lighting chain below, which wider frost keeps using. One effect instead of
    // three per plate is what makes moving glass (the entrance, a reflow) cheap.
    internal bool FusedOptics { get; set; }
    private bool _screenAlignedBackdrop;
    private Point _mappedOrigin = new(double.NaN, double.NaN);
    internal bool ScreenAlignedBackdrop
    {
        get => _screenAlignedBackdrop;
        set
        {
            if (_screenAlignedBackdrop == value) return;
            _screenAlignedBackdrop = value;
            if (value) LayoutUpdated += FollowBackdropLayout;
            else LayoutUpdated -= FollowBackdropLayout;
        }
    }
    private bool _fused;
    private ImageSource? _backdrop;
    private Geometry? _sourceClip, _sourceClipOutline;
    private Point _sourceClipOrigin;
    private readonly AdaptiveGlassAppearance _adaptiveAppearance = new();
    public double EffectiveGlassTint => AdaptiveGlassAppearance.TintOpacity(GlassTint, _adaptiveAppearance.Luminance);
    public Rect BackdropScreenBounds { get; set; } = Rect.Empty;
    public double GlassOpacity { get; set; } = 1;
    public double GlassFrost { get; set; }
    public double GlassGrain { get; set; } = .45;
    public double GlassDistortion { get; set; } = .65;
    public bool UseGlass { get; set; }
    internal bool ClassicMaterial { get; set; }
    public double GlassHighlight { get; set; } = .55;
    public double GlassHighlightWidth { get; set; } = 2.5;
    public double GlassSideDarkness { get; set; } = .55;
    public double GlassTint { get; set; } = .06;
    public DockSurface()
    {
        _overlay = new SurfaceOverlay(this); _tintLayer = new TintLayer(this);
        _backdropImage.Background = _backdropBrush; _backdropHost.Children.Add(_backdropImage);
        if ((RenderCapability.Tier >> 16) >= 2)
        {
            _refraction = new LiquidGlassEffect(); _backdropImage.Effect = _refraction;
            _lighting = new LiquidGlassEffect { LightingOnly = 1 };
        }
        AddVisualChild(_backdropHost); AddVisualChild(_tintLayer); AddVisualChild(_overlay);
    }
    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => ConstrainFrostToOutline?_frostClip:_backdropHost, 1 => _tintLayer, 2 => _overlay, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    protected override Size MeasureOverride(Size available) { _overlay.Measure(available); return new Size(); }
    protected override Size ArrangeOverride(Size finalSize) { if(ConstrainFrostToOutline){_frostClip.Measure(finalSize);_frostClip.Arrange(new Rect(finalSize));}_tintLayer.Arrange(new Rect(finalSize)); _overlay.Arrange(new Rect(finalSize)); ConfigureBackdrop(finalSize); return finalSize; }
    private sealed class TintLayer : FrameworkElement
    {
        private readonly DockSurface _owner;
        public TintLayer(DockSurface owner) { _owner = owner; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext drawing)
        {
            var color = _owner.GlassTintColor;
            if (_owner._geometry is null || !_owner.UseGlass || _owner.ClassicMaterial) return;
            if(color.A>0){var brush = new SolidColorBrush(color); brush.Freeze(); drawing.DrawGeometry(brush, null, _owner._geometry);}
            if(_owner._musicLight is not null&&_owner._musicLightAmount>.001&&!_owner._musicLightBounds.IsEmpty){
                // Local colour spill sits between the existing refraction and glass lighting passes.
                drawing.PushClip(_owner._geometry);drawing.PushOpacity(Math.Clamp(_owner._musicLightAmount,0,1)*.32*_owner.GlassOpacity);drawing.PushOpacityMask(_owner._musicFalloff);
                var bounds=_owner._musicLightBounds;bounds.Inflate(22,16);drawing.DrawRectangle(_owner._musicLight,null,bounds);drawing.Pop();drawing.Pop();drawing.Pop();
            }
        }
    }
    private sealed class SurfaceOverlay : FrameworkElement
    {
        private readonly DockSurface _owner;
        public SurfaceOverlay(DockSurface owner) { _owner = owner; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext drawing) => _owner.DrawOverlay(drawing);
    }
    // Set by transformed control-center cards; the Dock uses its usual monitor DPI.
    internal DpiScale? CapturePixelScale { get; set; }
    private Point BackdropOrigin()
    {
        if (ScreenAlignedBackdrop && PresentationSource.FromVisual(this) is { RootVisual: Visual root, CompositionTarget: { } target })
        {
            // PointToScreen rounds child coordinates to physical pixels; retain the layout's fractional offset.
            var offset = target.TransformToDevice.Transform(TransformToAncestor(root).Transform(new Point()));
            return root.PointToScreen(new Point()) + (Vector)offset;
        }
        return PointToScreen(new Point());
    }
    private void FollowBackdropLayout(object? sender, EventArgs e)
    {
        // A parent's final arrange offset is applied after its stretched child has been arranged.
        if (UseGlass && GlassOpacity > 0 && Backdrop is BitmapSource && IsLoaded &&
            PresentationSource.FromVisual(this) is not null && BackdropOrigin() != _mappedOrigin)
            ConfigureBackdrop(RenderSize);
    }
    private void ConfigureBackdrop(Size size)
    {
        UpdateGeometry(size);
        if(ClassicMaterial){_backdropHost.Visibility=Visibility.Collapsed;_overlay.Visibility=Visibility.Visible;_overlay.Effect=null;_overlay.Opacity=1;return;}
        var dpi = CapturePixelScale ?? VisualTreeHelper.GetDpi(this);
        if (UseGlass && Backdrop is BitmapSource sample && size.Width > 0 && size.Height > 0)
        {
            var adaptiveOrigin = BackdropScreenBounds.IsEmpty || PresentationSource.FromVisual(this) is null ? new Point() : BackdropOrigin();
            var adaptiveBounds = BackdropScreenBounds.IsEmpty ? new Rect(0, 0, sample.PixelWidth, sample.PixelHeight) : BackdropScreenBounds;
            // Exclude the source padding and rounded ends: only the pane's background.
            var region = new Int32Rect((int)Math.Floor(adaptiveOrigin.X - adaptiveBounds.X + size.Width * dpi.DpiScaleX * .1),
                (int)Math.Floor(adaptiveOrigin.Y - adaptiveBounds.Y + size.Height * dpi.DpiScaleY * .2),
                Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX * .8)), Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY * .6)));
            _adaptiveAppearance.Observe(sample, region, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        }
        bool materialVisible = UseGlass && GlassOpacity > 0 && Fill is SolidColorBrush materialFill && materialFill.Color.A > 0;
        _overlay.Visibility = !UseGlass || materialVisible ? Visibility.Visible : Visibility.Hidden;
        _overlay.Effect = UseGlass ? _lighting : null; _overlay.Opacity = UseGlass ? GlassOpacity : 1;
        if (_lighting is not null)
        {
            var physicalSize = new Point(Math.Max(1, size.Width * dpi.DpiScaleX), Math.Max(1, size.Height * dpi.DpiScaleY));
            _lighting.ControlProfile=new Point(0,CornerExponent);
            _lighting.SourceSize = physicalSize; _lighting.PlateSize = physicalSize; _lighting.PlateOrigin = new Point();
            _lighting.Shape = new Point(Radius, 0); _lighting.Material = new Point(dpi.DpiScaleX, 0);
            _lighting.Lighting = new Point(GlassHighlight, GlassHighlightWidth); _lighting.Sides = new Point(GlassSideDarkness, 0);
            _lighting.Tint = new Point(EffectiveGlassTint, 0);
        }
        bool visible = Backdrop is BitmapSource && UseGlass && GlassOpacity > 0 && Fill is SolidColorBrush fill && fill.Color.A > 0;
        _backdropHost.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
        if (!visible) return;
        var image = (BitmapSource)Backdrop!;
        var bounds = BackdropScreenBounds;
        Point origin;
        if (bounds.IsEmpty || PresentationSource.FromVisual(this) is null)
        {
            origin = new Point(); bounds = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        }
        else origin = BackdropOrigin();
        _mappedOrigin = origin;
        double frostRadius = 24 * Math.Pow(Math.Clamp(GlassFrost, 0, 1), 1.6);
        double reachX = (Math.Ceiling(frostRadius) + 3) * dpi.DpiScaleX, reachY = (Math.Ceiling(frostRadius) + 3) * dpi.DpiScaleY;
        int left = (int)Math.Clamp(Math.Floor(origin.X - bounds.X - reachX), 0, image.PixelWidth), top = (int)Math.Clamp(Math.Floor(origin.Y - bounds.Y - reachY), 0, image.PixelHeight);
        int right = (int)Math.Clamp(Math.Ceiling(origin.X - bounds.X + size.Width * dpi.DpiScaleX + reachX), left, image.PixelWidth), bottom = (int)Math.Clamp(Math.Ceiling(origin.Y - bounds.Y + size.Height * dpi.DpiScaleY + reachY), top, image.PixelHeight);
        var crop = new Int32Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));

        if (!ReferenceEquals(_backdropBrush.ImageSource, image)) _backdropBrush.ImageSource = image;
        var viewbox = new Rect((double)crop.X / image.PixelWidth, (double)crop.Y / image.PixelHeight, (double)crop.Width / image.PixelWidth, (double)crop.Height / image.PixelHeight);
        if (_backdropBrush.Viewbox != viewbox) _backdropBrush.Viewbox = viewbox;
        var imageRectangle = new Rect((bounds.X - origin.X + crop.X) / dpi.DpiScaleX, (bounds.Y - origin.Y + crop.Y) / dpi.DpiScaleY, crop.Width / dpi.DpiScaleX, crop.Height / dpi.DpiScaleY);
        // WPF's Gaussian BlurEffect, measured: sigma = floor(radius in device pixels) / 3, and no visible blur below
        // two pixels. The fused pass covers kernels up to three pixels (sigma <= 1) with a five-tap Gaussian.
        int kernel = (int)Math.Floor(frostRadius * dpi.DpiScaleX + 1e-9);
        bool fused = FusedOptics && _refraction is not null && _lighting is not null && ConstrainFrostToOutline && GlassTintColor.A == 0 && kernel <= 3;
        _fused = fused;
        _overlay.Clip = _geometry;
        _frostClip.Clip = ConstrainFrostToOutline && !fused ? _geometry : null;
        if (!fused && _geometry is not null)
        {
            if (!ReferenceEquals(_sourceClipOutline, _geometry) || _sourceClipOrigin != imageRectangle.TopLeft)
            {
                var clip = _geometry.Clone(); clip.Transform = new TranslateTransform(-imageRectangle.X, -imageRectangle.Y);
                clip.Freeze(); _sourceClip = clip; _sourceClipOutline = _geometry; _sourceClipOrigin = imageRectangle.TopLeft;
            }
            _backdropHost.Clip = _sourceClip;
        }
        if (fused)
        {
            _sourceClip = _sourceClipOutline = null;
            _backdropHost.Clip = null; _backdropHost.Effect = null; _backdropHost.Opacity = 1; _frostClip.Clip = null;
            _overlay.Visibility = Visibility.Hidden;
            _refraction!.Frost = FrostWeights(kernel);
            _refraction.Lighting = new Point(GlassHighlight, GlassHighlightWidth);
            _refraction.Tint = new Point(EffectiveGlassTint, Math.Clamp(GlassOpacity, 0, 1));
        }
        else
        {
            _backdropHost.Opacity = Math.Clamp(GlassOpacity, 0, 1);
            _frost.Radius = frostRadius;
            _backdropHost.Effect = _frost.Radius > 0 ? _frost : null;
        }
        _refraction?.SetFused(fused);
        _backdropHost.Measure(imageRectangle.Size); _backdropHost.Arrange(imageRectangle);
        if (_refraction is not null)
        {
            _refraction.ControlProfile=new Point(0,CornerExponent);
            _refraction.SourceSize = new Point(crop.Width, crop.Height);
            _refraction.PlateOrigin = new Point(origin.X - bounds.X - crop.X, origin.Y - bounds.Y - crop.Y);
            _refraction.PlateSize = new Point(size.Width * dpi.DpiScaleX, size.Height * dpi.DpiScaleY);
            _refraction.Shape = new Point(Radius, GlassIntensity);
            _refraction.Material = new Point(dpi.DpiScaleX, GlassFrost);
            _refraction.Texture = new Point(GlassGrain, GlassDistortion); _refraction.WorldOrigin = new Point(bounds.X + crop.X, bounds.Y + crop.Y);
        }
    }
    // Normalised five-tap weights of WPF's frost kernel (sigma = kernel / 3) at 0, 1 and 2 pixels; none below two pixels.
    private static System.Windows.Media.Media3D.Point4D FrostWeights(int kernel)
    {
        if (kernel <= 1) return new System.Windows.Media.Media3D.Point4D();
        double sigma = kernel / 3d, g0 = 1, g1 = Math.Exp(-1 / (2 * sigma * sigma)), g2 = Math.Exp(-4 / (2 * sigma * sigma)), sum = g0 + 2 * g1 + 2 * g2;
        return new System.Windows.Media.Media3D.Point4D(g0 / sum, g1 / sum, g2 / sum, 1);
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new SurfacePeer(this);
    private sealed class SurfacePeer : FrameworkElementAutomationPeer
    {
        public SurfacePeer(DockSurface owner) : base(owner) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => false;
    }
    public Brush? Fill { get; set; }
    public Brush? Stroke { get; set; }
    public double StrokeWidth { get; set; } = 1;
    public double Radius { get; set; } = 22;
    public double CornerExponent {get;set;}
    public double GlassIntensity { get; set; }
    public ImageSource? Backdrop
    {
        get => _backdrop;
        set
        {
            _backdrop = value; _backdropBrush.ImageSource = value;
            InvalidateArrange(); InvalidateVisual();
        }
    }
    private Size _lastSize;
    private double _lastRadius = -1, _lastStroke = -1, _lastExponent=-1;
    private Geometry? _geometry;
    public static Geometry CreateGeometry(Size size, double radius, double stroke = 0, double exponent = 0)
    {
        double inset = Math.Max(0, stroke) / 2;
        var rect = new Rect(inset, inset, Math.Max(0, size.Width - inset * 2), Math.Max(0, size.Height - inset * 2));
        double maximum = Math.Min(rect.Width, rect.Height) / 2;
        double fraction = Math.Clamp(radius / 100, 0, 1);
        double r = maximum * fraction;
        if ((fraction >= 1 && exponent <= 0) || fraction <= 0 || maximum <= 0)
        {
            var capsule = new RectangleGeometry(rect, r, r); capsule.Freeze(); return capsule;
        }
        var profile = exponent==1.5?CapsuleProfile():Profile(exponent>=2?exponent:3 - Math.Pow(fraction, 8));
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            double left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom;
            path.BeginFigure(new Point(left + r, top), true, true);
            path.LineTo(new Point(right - r, top), true, false);
            Corner(path, profile, (x, y) => new Point(right - r + x * r, top + y * r));
            path.LineTo(new Point(right, bottom - r), true, false);
            Corner(path, profile, (x, y) => new Point(right - y * r, bottom - r + x * r));
            path.LineTo(new Point(left + r, bottom), true, false);
            Corner(path, profile, (x, y) => new Point(left + r - x * r, bottom - y * r));
            path.LineTo(new Point(left, top + r), true, false);
            Corner(path, profile, (x, y) => new Point(left + y * r, top + r - x * r));
        }
        geometry.Freeze(); return geometry;
    }
    private static List<(Point Start, Point A, Point B, Point End)> CapsuleProfile()
    {
        const double angle=.055;double slope=Math.Tan(angle),r=slope/(3*(1-Math.Cos(angle))+slope*(1-Math.Sin(angle)));
        double x=1-r+r*Math.Sin(angle),y=r*(1-Math.Cos(angle));
        var start=new Point();var join=new Point(x,y);double end=Math.PI/4,k=4d/3*Math.Tan((end-angle)/4);
        var finish=new Point(1-r+r*Math.Sin(end),r-r*Math.Cos(end));
        return new(){(start,new Point(x/3,0),new Point(2*x/3,0),join),
            (join,new Point(x+k*r*Math.Cos(angle),y+k*r*Math.Sin(angle)),new Point(finish.X-k*r*Math.Cos(end),finish.Y-k*r*Math.Sin(end)),finish)};
    }
    private static List<(Point Start, Point A, Point B, Point End)> Profile(double exponent)
    {
        var segments = new List<(Point, Point, Point, Point)>();
        const int count = 12;
        double middle = Math.Pow(.5, 1 / exponent);
        double Y(double x) => 1 - Math.Pow(Math.Max(0, 1 - Math.Pow(x, exponent)), 1 / exponent);
        double Slope(double x) => x == 0 ? 0 : Math.Pow(x, exponent - 1) * Math.Pow(1 - Math.Pow(x, exponent), 1 / exponent - 1);
        for (int i = 0; i < count; i++)
        {
            double x0 = middle * i / count, x1 = middle * (i + 1) / count, step = (x1 - x0) / 3;
            var start = new Point(x0, Y(x0)); var end = new Point(x1, Y(x1));
            var a = new Point(x0 + step, start.Y + Slope(x0) * step);
            var b = new Point(x1 - step, Math.Max(0, end.Y - Slope(x1) * step));
            segments.Add((start, a, b, end));
        }
        return segments;
    }
    private static void Corner(StreamGeometryContext path, List<(Point Start, Point A, Point B, Point End)> profile, Func<double, double, Point> convert)
    {
        foreach (var segment in profile) path.BezierTo(convert(segment.A.X, segment.A.Y), convert(segment.B.X, segment.B.Y), convert(segment.End.X, segment.End.Y), true, false);
        for (int i = profile.Count - 1; i >= 0; i--)
        {
            var segment = profile[i];
            path.BezierTo(convert(1 - segment.B.Y, 1 - segment.B.X), convert(1 - segment.A.Y, 1 - segment.A.X), convert(1 - segment.Start.Y, 1 - segment.Start.X), true, false);
        }
    }
    private void UpdateGeometry(Size size)
    {
        if (_geometry is null || _lastSize != size || _lastRadius != Radius || _lastStroke != StrokeWidth || _lastExponent!=CornerExponent)
        {
            _geometry = CreateGeometry(size, Radius, StrokeWidth,CornerExponent);
            _lastSize = size; _lastRadius = Radius; _lastStroke = StrokeWidth;_lastExponent=CornerExponent;
        }
    }
    protected override void OnRender(DrawingContext drawing)
    {
        UpdateGeometry(RenderSize);
        // Clip the material children, not the outer surface: its ambient shadow
        // must be able to extend beyond the rounded outline.
        // A fused plate clips itself in its shader; its outline clips stay off.
        _overlay.Clip = _geometry;_frostClip.Clip=ConstrainFrostToOutline&&!_fused?_geometry:null;
        ConfigureBackdrop(RenderSize); _overlay.InvalidateVisual(); _tintLayer.InvalidateVisual();
    }
    private void DrawOverlay(DrawingContext drawing)
    {
        if (_geometry is null) return;
        if (!ClassicMaterial && UseGlass && _lighting is not null) drawing.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        else drawing.DrawGeometry(Fill, StrokeWidth > 0 && Stroke is not null ? new Pen(Stroke, StrokeWidth) : null, _geometry);
    }
}
