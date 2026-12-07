using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using Rectangle = System.Drawing.Rectangle;

namespace DockForWindows.Views;

internal sealed class DockPopupGlass : IDisposable
{
    private readonly Window _window;
    private Palette _palette;
    private readonly GlassBackdropService _capture = new();
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _cancellation;
    private readonly FramePerformance _performance = new();
    private bool _wantsGlass;
    private WriteableBitmap? _frame;
    internal event Action? FirstFrameReady;
    internal event Action? BackdropUpdated;
    private bool _firstFrameReady;
    internal TimeSpan RefreshInterval { get => _timer.Interval; set => _timer.Interval = value; }
    internal bool AdaptiveFramePacing { get; set; }
    internal bool SeedFromScreenOnStart { get; set; } = true;
    internal bool RequiresBackdrop => _wantsGlass;
    private bool _started;
    private long _lastBackdropChange;
    private Task? _seedTask;
    private int _seedGeneration;
    private bool _busy, _disposed, _loggedFailure;
    internal DockSurface Surface { get; } = new() { IsHitTestVisible = false, ConstrainFrostToOutline = true };
    internal bool HasBackdrop => _frame is not null;

    internal void PrepareBackdrop()
    {
        if (_disposed || !_wantsGlass || _window.IsVisible) return;
        _seedTask ??= SeedFromScreen();
    }
    internal void ReleasePreparedBackdrop()
    {
        if (_disposed || _window.IsVisible) return;
        _seedGeneration++; _seedTask = null; _frame = null; Surface.Backdrop = null; _firstFrameReady = false;
    }

    internal DockPopupGlass(Window window, DockSettings settings, Palette palette)
    {
        _cancellation = _lifetime.Token;
        _window = window;
        ComposedPopupSurface.Attach(window,Surface);
        _palette = palette;
        ApplyMaterial(Surface, settings, palette);
        Surface.Radius = Math.Min(35, Surface.Radius);
        if (palette.ShadowEnabled)
            Surface.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = palette.ShadowBlur,
                ShadowDepth = 5, Opacity = palette.ShadowOpacity, RenderingBias = RenderingBias.Performance };
        _wantsGlass = Surface.UseGlass && !SystemParameters.IsRemoteSession && Surface.GlassOpacity > 0;
        if (Surface.UseGlass)
        {
            Surface.UseGlass = false;
            Surface.Fill = new SolidColorBrush(Color.FromArgb(220, 25, 25, 28));
        }
        _timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(32) };
        _timer.Tick += Refresh;
    }

    internal static void ApplyMaterial(DockSurface surface, DockSettings settings, Palette palette)
    {
        surface.Fill = palette.Surface;
        surface.Stroke = palette.Line;
        surface.StrokeWidth = settings.Theme == DockTheme.Glass ? 0 : palette.BorderThickness;
        surface.Radius = palette.CornerRadius;
        surface.GlassIntensity = palette.GlassIntensity;
        surface.UseGlass = settings.Theme == DockTheme.Glass && !SystemParameters.HighContrast;
        surface.GlassDistortion = settings.GlassDistortion;
        surface.GlassHighlight = settings.GlassHighlight;
        surface.GlassHighlightWidth = settings.GlassHighlightWidth;
        surface.GlassSideDarkness = settings.GlassSideDarkness;
        surface.GlassTint = settings.GlassTint;
        surface.GlassTintColor = GlassTint.Resolve(settings);
        surface.GlassOpacity = settings.GlassOpacity;
        surface.GlassFrost = settings.GlassFrost;
        surface.GlassGrain = settings.GlassGrain;
        surface.InvalidateVisual();
    }

    internal double ObserveLuminance(AdaptiveGlassAppearance contrast, FrameworkElement region, double now, bool synchronize = false)
    {
        var surface = Surface;
        if (surface.UseGlass && surface.Backdrop is BitmapSource frame &&
            !surface.BackdropScreenBounds.IsEmpty && PresentationSource.FromVisual(region) is not null && region.ActualWidth > 0 && region.ActualHeight > 0)
        {
            var a = region.PointToScreen(new Point());
            var b = region.PointToScreen(new Point(region.ActualWidth, region.ActualHeight));
            if (surface.BackdropScreenBounds.Contains(new Rect(a, b))) contrast.Observe(frame, new Int32Rect((int)Math.Floor(a.X - surface.BackdropScreenBounds.X),
                (int)Math.Floor(a.Y - surface.BackdropScreenBounds.Y), Math.Max(1, (int)Math.Ceiling(b.X - a.X)),
                Math.Max(1, (int)Math.Ceiling(b.Y - a.Y))), now, synchronize);
        }
        else if (surface.Fill is SolidColorBrush fill)
            contrast.Advance((.2126 * fill.Color.R + .7152 * fill.Color.G + .0722 * fill.Color.B) / 255, .1);
        double luminance = contrast.Luminance;
        if (surface.UseGlass)
        {
            Color tint = surface.GlassTintColor;
            double alpha = tint.A / 255d;
            luminance = luminance * (1 - alpha) + (.2126 * tint.R + .7152 * tint.G + .0722 * tint.B) / 255 * alpha;
            double veil = surface.Fill is SolidColorBrush veilFill && veilFill.Color.A > 0 ? surface.EffectiveGlassTint * surface.GlassOpacity : 0;
            luminance *= 1 - veil;
        }
        return luminance;
    }

    internal void UpdateMaterial(DockSettings settings, Palette palette)
    {
        if (_disposed) return;
        _palette = palette;
        ApplyMaterial(Surface, settings, palette);
        _wantsGlass = Surface.UseGlass && !SystemParameters.IsRemoteSession && Surface.GlassOpacity > 0;
        if (!_wantsGlass) Surface.Backdrop = null;
        else if (_frame is not null) Surface.Backdrop = _frame;
        else
        {
            Surface.UseGlass = false;
            Surface.Fill = new SolidColorBrush(Color.FromArgb(220, 25, 25, 28));
        }
        if (_window.IsLoaded) Start();
    }
    internal void Start()
    {
        if (!_wantsGlass || _disposed || _started) return;
        _started = true;
        if (AdaptiveFramePacing)
        {
            _capture.RetainWindowSamples = true;
            _performance.Detect(new WindowInteropHelper(_window).Handle);
            ControlMotion.RefreshRate = _performance.RefreshRate;
            _lastBackdropChange = Stopwatch.GetTimestamp();
            _ = StartAdaptive();
            return;
        }
        _timer.Start();
        Refresh(null, EventArgs.Empty);
    }

    private async Task StartAdaptive()
    {
        if (SeedFromScreenOnStart) await (_seedTask ??= SeedFromScreen());
        if (!_disposed) await CaptureLoop();
    }

    private async Task SeedFromScreen()
    {
        if (_disposed || _frame is not null) return;
        int generation = _seedGeneration;
        var handle = new WindowInteropHelper(_window).Handle;
        if (!NativeMethods.GetWindowRect(handle, out var bounds)) return;
        var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
        var result = await Task.Run(() => GlassBackdropService.ReadScreen(request, dpi));
        if (_disposed || generation != _seedGeneration || _frame is not null || result is not { } pixels) return;
        Present(pixels, request, dpi);
    }

    private async Task CaptureLoop()
    {
        try
        {
            while (!_disposed)
            {
                long started = Stopwatch.GetTimestamp();
                if (await CaptureFrame()) _lastBackdropChange = Stopwatch.GetTimestamp();
                bool settled = Stopwatch.GetElapsedTime(_lastBackdropChange).TotalSeconds > .5;
                double period = 1000 / (settled ? 30 : Math.Clamp(_performance.RefreshRate, 30, 360));
                double remaining = period - Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, remaining)), _cancellation);
            }
        }
        catch (OperationCanceledException) when (_disposed) { }
    }

    private async void Refresh(object? sender, EventArgs args) => await CaptureFrame();

    private async Task<bool> CaptureFrame()
    {
        if (_busy || _disposed || !_wantsGlass || !_window.IsVisible || (_firstFrameReady && _window.Opacity <= 0)) return false;
        var handle = new WindowInteropHelper(_window).Handle;
        if (!NativeMethods.GetWindowRect(handle, out var bounds)) return false;
        var request = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        double dpi = Math.Max(.5, NativeMethods.GetDpiForWindow(handle) / 96d);
        _busy = true;
        try
        {
            // ReadPixels lends its buffer until the next call. The UI uploads it before releasing _busy.
            var result = await Task.Run(() => _capture.ReadPixels(handle, request, dpi));
            if (_disposed || result is not { } pixels) return false;
            return Present(pixels, request, dpi);
        }
        catch (Exception e)
        {
            if (!_loggedFailure) { Trace.TraceWarning($"Dock popup backdrop: {e}"); _loggedFailure = true; }
            return false;
        }
        finally
        {
            _busy = false;
            if (_disposed) _capture.Dispose();
        }
    }



    private bool Present(GlassBackdropService.PixelFrame pixels, Rectangle request, double dpi)
    {
        if (_disposed || !_wantsGlass) return false;
        if (!NativeMethods.GetWindowRect(new WindowInteropHelper(_window).Handle, out var current) ||
            current.Left != request.Left || current.Top != request.Top || current.Right != request.Right || current.Bottom != request.Bottom ||
            Math.Abs(NativeMethods.GetDpiForWindow(new WindowInteropHelper(_window).Handle) / 96d - dpi) > .001) return false;
        bool resized = _frame is null || _frame.PixelWidth != pixels.Width || _frame.PixelHeight != pixels.Height;
        if (resized) _frame = new WriteableBitmap(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgra32, null);
        if (resized || pixels.Changed)
            _frame!.WritePixels(new Int32Rect(0, 0, pixels.Width, pixels.Height), pixels.Pixels, pixels.Width * 4, 0);
        int pad = (int)Math.Ceiling(24 * dpi);
        var screenBounds = new Rect(request.Left - pad, request.Top - pad, pixels.Width, pixels.Height);
        if (resized || pixels.Changed || Surface.BackdropScreenBounds != screenBounds)
        {
            Surface.BackdropScreenBounds = screenBounds;
            Surface.UseGlass = true;
            Surface.Fill = _palette.Surface;
            Surface.Backdrop = _frame;
            if (!_firstFrameReady) { _firstFrameReady = true; FirstFrameReady?.Invoke(); }
        }
        BackdropUpdated?.Invoke();
        return resized || pixels.Changed;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel(); _lifetime.Dispose();
        _timer.Stop();
        _timer.Tick -= Refresh;
        Surface.Backdrop = null;
        _frame = null;
        BackdropUpdated = null;
        FirstFrameReady = null;
        if (!_busy) _capture.Dispose();
    }
}
