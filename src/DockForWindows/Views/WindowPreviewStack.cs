using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using DockForWindows.Models;
using DockForWindows.Services;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed class WindowPreviewStack : IDisposable
{
    private readonly DockWindow _owner;
    private readonly FrameworkElement _anchor;
    private readonly DockEdge _edge;
    private readonly Action _closed;
    private readonly Window _popup;
    private readonly DockPopupGlass _glass;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _navigation = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _range = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<PreviewCard> _cards = new();
    private TrackedWindow[] _windows = Array.Empty<TrackedWindow>();
    private nint _handle;
    private int _index, _capacity;
    private bool _disposed;
    private long _nextResizeCheck;
    private readonly DispatcherTimer _fade = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _fadeDeadline = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private long _fadeStart;
    private byte _thumbOpacity;
    private Rect? _placementAnchor;
    internal bool IsOpen => !_disposed && _popup.IsVisible;
    internal bool PointerInside => NativeMethods.GetCursorPos(out var p) && Contains(new Point(p.X, p.Y));
    internal int SelectedIndex => _index;
    internal int WindowCount => _windows.Length;

    internal WindowPreviewStack(DockWindow owner, FrameworkElement anchor, DockEdge edge, Action closed)
    {
        _owner = owner; _anchor = anchor; _edge = edge; _closed = closed;
        var palette = owner.PreviewPalette;
        _popup = new Window { Owner = owner, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, ShowActivated = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
            AllowsTransparency = true, Opacity = 0, Left = -32000, Top = -32000, Width = 1, Height = 1, Background = Brushes.Transparent,
            Foreground = palette.Text, Title = LocalizedText.Get("Dock 窗口预览"), UseLayoutRounding = true };
        _glass = owner.CreatePreviewGlass(_popup);
        _glass.Surface.Radius = Math.Min(12, _glass.Surface.Radius);
        _glass.Surface.Effect = null;
        _glass.Surface.Fill = palette.Surface;
        _glass.FirstFrameReady += Reveal;
        _glass.BackdropUpdated += UpdateContrast;
        _fade.Tick += FadeTick;
        _fadeDeadline.Interval = TimeSpan.FromMilliseconds(180);
        _fadeDeadline.Tick += (_, _) => Reveal();
        var root = new Grid();
        root.Children.Add(_glass.Surface);
        var content = new DockPanel { Margin = new Thickness(5), LastChildFill = true };
        DockPanel.SetDock(_navigation, Dock.Bottom);
        _navigation.Children.Add(PageButton("‹", 120));
        _navigation.Children.Add(_range);
        _navigation.Children.Add(PageButton("›", -120));
        content.Children.Add(_navigation);
        content.Children.Add(_row);
        root.Children.Add(content);
        _popup.Content = root;
        _popup.MouseWheel += (_, e) => { Scroll(e.Delta); e.Handled = true; };
        _popup.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(_popup);
            _handle = source.Handle;
            long style = (long)NativeMethods.GetWindowLongPtr(_handle, -20);
            SetWindowLongPtr(_handle, -20, new nint(style | 0x08000000 | 0x80));
            source.AddHook((nint h, int m, nint w, nint l, ref bool handled) =>
            {
                if (m != 0x0021) return 0;
                handled = true;
                return 3; // MA_NOACTIVATE
            });
        };
        _popup.Closed += (_, _) => Release();
    }

    private void UpdateContrast()
    {
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        foreach (var card in _cards) card.UpdateContrast(now);
    }
    private void Reveal()
    {
        if (_disposed || _popup.Opacity > 0) return;
        _fadeDeadline.Stop();
        _popup.Opacity = 1;
        _fadeStart = Stopwatch.GetTimestamp();
        _fade.Start();
    }

    private void FadeTick(object? sender, EventArgs e)
    {
        double progress = Math.Clamp((Stopwatch.GetTimestamp() - _fadeStart) / (double)Stopwatch.Frequency / .14, 0, 1);
        _thumbOpacity = (byte)Math.Round(255 * (1 - Math.Pow(1 - progress, 3)));
        foreach (var card in _cards) card.UpdateThumbnail();
        UpdateContrast();
        if (progress >= 1) _fade.Stop();
    }

    private Button PageButton(string text, int delta)
    {
        var button = new Button { Content = text, Width = 32, Height = 24, Focusable = false, Foreground = _owner.PreviewPalette.Text,
            Background = Brushes.Transparent, BorderThickness = new Thickness(), Cursor = Cursors.Hand };
        AutomationProperties.SetName(button, delta > 0 ? LocalizedText.Get("上一页") : LocalizedText.Get("下一页"));
        button.Click += (_, _) => Scroll(delta);
        return button;
    }

    internal void Show(IReadOnlyList<TrackedWindow> windows) => Update(windows);
    internal void Update(IReadOnlyList<TrackedWindow> windows)
    {
        if (_disposed) return;
        if (_windows.Length != 0 && windows.Count == _windows.Length && windows.SequenceEqual(_windows))
        {
            if (Environment.TickCount64 < _nextResizeCheck) return;
            _nextResizeCheck = Environment.TickCount64 + 500;
            if (_windows.All(w => NativeMethods.IsWindow(w.Handle)))
            {
                Place();
                return;
            }
        }
        var oldFirst = _windows.Length == 0 ? 0 : _windows[_index].Handle;
        _windows = windows.Where(w => NativeMethods.IsWindow(w.Handle) && NativeMethods.IsWindowVisible(w.Handle)).ToArray();
        if (_windows.Length == 0) { Dispose(); return; }
        _index = Math.Max(0, Array.FindIndex(_windows, w => w.Handle == oldFirst));
        Place();
    }

    internal void Scroll(int delta)
    {
        if (_disposed || delta == 0 || _windows.Length <= _capacity) return;
        _index += delta > 0 ? -_capacity : _capacity;
        if (_index < 0) _index = (_windows.Length - 1) / _capacity * _capacity;
        if (_index >= _windows.Length) _index = 0;
        Place();
    }

    internal bool Contains(Point point) => IsOpen && NativeMethods.GetWindowRect(_handle, out var r) &&
        point.X >= r.Left && point.X < r.Right && point.Y >= r.Top && point.Y < r.Bottom;

    internal static double ImageWidth(double aspect, double imageHeight) =>
        Math.Clamp(imageHeight * Math.Max(.01, aspect), 150 * imageHeight / 124, 228 * imageHeight / 124);

    private void Place()
    {
        if (PresentationSource.FromVisual(_anchor) is null) { Dispose(); return; }
        var anchor = _placementAnchor ??= new Rect(_anchor.PointToScreen(new Point()),
            _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
        var a = anchor.TopLeft;
        var b = anchor.BottomRight;
        var area = Forms.Screen.FromPoint(new System.Drawing.Point((int)((a.X+b.X)/2), (int)((a.Y+b.Y)/2))).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(_anchor);
        bool vertical = _edge != DockEdge.Bottom;
        double gap = 16 * dpi.DpiScaleX, maxWidth = area.Width - 2 * gap;
        if (_edge == DockEdge.Left) maxWidth = area.Right - b.X - 2 * gap;
        if (_edge == DockEdge.Right) maxWidth = a.X - area.Left - 2 * gap;
        double maxHeight = area.Height - 2 * gap;
        double span = Math.Max(1, (vertical ? maxHeight / dpi.DpiScaleY : maxWidth / dpi.DpiScaleX) - 10);
        _capacity = Math.Max(1, (int)((span + 4) / (vertical ? 160 : 162)));
        if (_windows.Length <= _capacity) _index = 0;
        int count = Math.Min(_capacity, _windows.Length - _index);
        if (!_popup.IsVisible) _popup.Show();
        _row.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        while (_cards.Count < count)
        {
            var card = new PreviewCard(this);
            _cards.Add(card); _row.Children.Add(card);
        }
        while (_cards.Count > count)
        {
            var card = _cards[^1]; card.ReleaseThumbnail();
            _cards.RemoveAt(_cards.Count-1); _row.Children.Remove(card);
        }
        for (int i = 0; i < count; i++) _cards[i].Bind(_windows[_index+i]);
        double imageHeight = 124;
        double CardWidth(int i, double h) => ImageWidth(_cards[i].Aspect, h) + 8;
        double CardHeight(double h) => h + 21 + 8;
        double TotalSpan(double h) => vertical ? count * CardHeight(h) + (count - 1) * 4 :
            Enumerable.Range(0, count).Sum(i => CardWidth(i, h)) + (count - 1) * 4;
        while (imageHeight > 48 && TotalSpan(imageHeight) > span) imageHeight -= 4;
        while (count > 1 && TotalSpan(imageHeight) > span)
        {
            var card = _cards[^1]; card.ReleaseThumbnail();
            _cards.RemoveAt(_cards.Count-1); _row.Children.Remove(card); count--;
        }
        bool paged = _windows.Length > count;
        _capacity = count;
        double commonWidth = Enumerable.Range(0, count).Max(i => CardWidth(i, imageHeight));
        double contentWidth = vertical ? commonWidth : TotalSpan(imageHeight);
        double contentHeight = vertical ? TotalSpan(imageHeight) : CardHeight(imageHeight);
        int width = Math.Max(1,(int)Math.Round((10 + contentWidth) * dpi.DpiScaleX));
        int height = Math.Max(1,(int)Math.Round((10 + contentHeight + (paged ? 24 : 0)) * dpi.DpiScaleY));
        double x = _edge switch { DockEdge.Left => b.X + gap, DockEdge.Right => a.X - gap - width, _ => (a.X + b.X - width)/2 };
        double y = _edge == DockEdge.Bottom ? a.Y - gap - height : (a.Y + b.Y - height)/2;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right-width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom-height));
        NativeMethods.SetWindowPos(_handle, -1, (int)Math.Round(x), (int)Math.Round(y), width, height, 0x10);
        _navigation.Visibility = paged ? Visibility.Visible : Visibility.Collapsed;
        _range.Text = $"{_index+1}–{_index+count} / {_windows.Length}";
        for (int i = 0; i < count; i++)
        {
            var card = _cards[i];
            card.Width = vertical ? commonWidth : CardWidth(i, imageHeight);
            card.Height = CardHeight(imageHeight);
            card.Margin = vertical ? new Thickness(0, i == 0 ? 0 : 4, 0, 0) : new Thickness(i == 0 ? 0 : 4, 0, 0, 0);
        }
        _popup.UpdateLayout();
        foreach (var card in _cards) card.UpdateThumbnail();
        UpdateContrast();
        _glass.Start();
        if (_popup.Opacity == 0)
            _fadeDeadline.Start();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Release();
        _popup.Close();
    }

    private void Release()
    {
        if (_disposed) return;
        _disposed = true;
        _fade.Stop();
        _fadeDeadline.Stop();
        foreach (var card in _cards) card.ReleaseThumbnail();
        _glass.Dispose();
        _cards.Clear();
        _closed();
    }

    private sealed class PreviewCard : Grid
    {
        private readonly WindowPreviewStack _stack;
        private readonly TextBlock _title = new() { FontSize = 11, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,0,0) };
        private readonly TextBlock _fallback = new() { Text = LocalizedText.Get("无法获取预览 · 点击切换窗口"), TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly Grid _picture = new();
        private readonly Button _close;
        private readonly SquircleBorder _highlight;
        private readonly SolidColorBrush _hover;
        private readonly SolidColorBrush _ink;
        private readonly AdaptiveGlassAppearance _contrast = new();
        private bool? _lightInk;
        private TrackedWindow? _window, _pressed;
        private nint _thumbnail;
        private NativeMethods.WindowRect _lastDestination;
        private NativeMethods.WindowRect _source;
        private byte _lastOpacity;
        internal double Aspect => _source.Bottom > _source.Top && _source.Right > _source.Left
            ? (double)(_source.Right - _source.Left) / (_source.Bottom - _source.Top) : 16d / 9;

        internal PreviewCard(WindowPreviewStack stack)
        {
            _stack = stack;
            var palette = stack._owner.PreviewPalette;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            _ink = new SolidColorBrush(((SolidColorBrush)palette.Text).Color);
            _title.Foreground = _fallback.Foreground = _ink;
            _hover = new SolidColorBrush(_ink.Color) { Opacity = .14 };
            _highlight = new SquircleBorder { Background = Brushes.Transparent, IsHitTestVisible = false };
            Children.Add(_highlight);
            SizeChanged += (_, _) => _highlight.CornerRadius = new CornerRadius(Math.Max(0, Math.Min(ActualWidth, ActualHeight)*stack._glass.Surface.Radius/200-7));
            var body = new Grid { Margin = new Thickness(4) };
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(21) });
            body.RowDefinitions.Add(new RowDefinition());
            var header = new DockPanel();
            var icon = new Image { Source = (stack._anchor as DockTile)?.Item.Icon, Width = 15, Height = 15, Stretch = Stretch.Uniform };
            DockPanel.SetDock(icon,Dock.Left);
            _close = new Button { Content = "×", FontSize = 14, Width = 22, Height = 22, Padding = new Thickness(0),
                Foreground = _ink, Background = _hover, BorderThickness = new Thickness(), Visibility = Visibility.Hidden,
                Focusable = false, ToolTip = LocalizedText.Get("关闭窗口") };
            var chrome = new FrameworkElementFactory(typeof(Border));
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            chrome.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Button.Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            chrome.AppendChild(presenter);
            _close.Template = new ControlTemplate(typeof(Button)) { VisualTree = chrome };
            AutomationProperties.SetName(_close, LocalizedText.Get("关闭窗口"));
            _close.Click += (_, e) => { if (_window is {} w) stack._owner.CloseTrackedWindow(w); e.Handled = true; };
            DockPanel.SetDock(_close, Dock.Right);
            header.Children.Add(icon); header.Children.Add(_close); header.Children.Add(_title);
            body.Children.Add(header);
            _picture.Children.Add(_fallback);
            Grid.SetRow(_picture, 1); body.Children.Add(_picture);
            Children.Add(body);
            MouseEnter += (_, _) => { _highlight.Background = _hover; _close.Visibility = Visibility.Visible; };
            MouseLeave += (_, _) => { _highlight.Background = Brushes.Transparent; _close.Visibility = Visibility.Hidden; _pressed = null; };
            MouseLeftButtonDown += (_, e) => { _pressed = _window; e.Handled = true; };
            MouseLeftButtonUp += (_, e) =>
            {
                if (_pressed is {} w && _window?.Handle == w.Handle) { stack.Dispose(); stack._owner.ActivateTrackedWindow(w); }
                _pressed = null; e.Handled = true;
            };
        }

        internal void UpdateContrast(double now)
        {
            if (SystemParameters.HighContrast)
            {
                _ink.Color = SystemColors.WindowTextColor;
                return;
            }
            double luminance = _stack._glass.ObserveLuminance(_contrast, _title, now);
            bool light = AdaptiveGlassAppearance.LightIndicator(luminance, _lightInk);
            _lightInk = light;
            _ink.Color = light ? Colors.White : Colors.Black;
            _hover.Color = _ink.Color;
        }
        internal void Bind(TrackedWindow window)
        {
            if (_window?.Handle != window.Handle)
            {
                ReleaseThumbnail();
                if (DwmRegisterThumbnail(_stack._handle, window.Handle, out _thumbnail) < 0) _thumbnail = 0;
            }
            _source = default;
            if (_thumbnail != 0 && DwmQueryThumbnailSourceSize(_thumbnail, out var size) >= 0 && size.Width > 0 && size.Height > 0)
            {
                // Match Atrium's extended-frame crop to omit invisible resize borders.
                _source = new NativeMethods.WindowRect { Right = size.Width, Bottom = size.Height };
                if (NativeMethods.GetWindowRect(window.Handle, out var bounds) && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top &&
                    DwmGetWindowAttribute(window.Handle, 9, out var frame, Marshal.SizeOf<NativeMethods.WindowRect>()) >= 0)
                {
                    double sx = (double)size.Width / (bounds.Right - bounds.Left), sy = (double)size.Height / (bounds.Bottom - bounds.Top);
                    var crop = new NativeMethods.WindowRect { Left = Math.Clamp((int)Math.Round((frame.Left - bounds.Left) * sx), 0, size.Width),
                        Top = Math.Clamp((int)Math.Round((frame.Top - bounds.Top) * sy), 0, size.Height),
                        Right = Math.Clamp((int)Math.Round((frame.Right - bounds.Left) * sx), 0, size.Width),
                        Bottom = Math.Clamp((int)Math.Round((frame.Bottom - bounds.Top) * sy), 0, size.Height) };
                    if (crop.Right > crop.Left && crop.Bottom > crop.Top) _source = crop;
                }
            }
            _window = window;
            _title.Text = window.Title;
            _title.ToolTip = window.Title;
            AutomationProperties.SetName(this, window.Title);
        }

        internal void UpdateThumbnail()
        {
            if (_thumbnail == 0 || _picture.ActualWidth <= 0 || _picture.ActualHeight <= 0 ||
                DwmQueryThumbnailSourceSize(_thumbnail, out var source) < 0 || source.Width <= 0 || source.Height <= 0)
            {
                _fallback.Visibility = Visibility.Visible;
                return;
            }
            var dpi = VisualTreeHelper.GetDpi(_picture);
            var origin = _picture.TranslatePoint(new Point(), _stack._popup);
            double bw = _picture.ActualWidth*dpi.DpiScaleX, bh = _picture.ActualHeight*dpi.DpiScaleY;
            int sourceWidth = _source.Right - _source.Left, sourceHeight = _source.Bottom - _source.Top;
            double scale = Math.Min(bw/Math.Max(1,sourceWidth), bh/Math.Max(1,sourceHeight));
            int width = Math.Max(1,(int)Math.Round(sourceWidth*scale)), height = Math.Max(1,(int)Math.Round(sourceHeight*scale));
            int x = (int)Math.Round(origin.X*dpi.DpiScaleX + (bw-width)/2), y = (int)Math.Round(origin.Y*dpi.DpiScaleY + (bh-height)/2);
            var dest = new NativeMethods.WindowRect { Left=x, Top=y, Right=x+width, Bottom=y+height };
            if (_fallback.Visibility == Visibility.Collapsed && _lastDestination.Equals(dest) && _lastOpacity == _stack._thumbOpacity) return;
            var properties = new ThumbnailProperties { Flags=1|2|4|8|16, Destination=dest, Source=_source, Opacity=_stack._thumbOpacity, Visible=true };
            _fallback.Visibility = DwmUpdateThumbnailProperties(_thumbnail, ref properties) >= 0 ? Visibility.Collapsed : Visibility.Visible;
            _lastDestination = dest; _lastOpacity = _stack._thumbOpacity;
        }

        internal void ReleaseThumbnail()
        {
            if (_thumbnail != 0) DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = 0;
            _fallback.Visibility = Visibility.Visible;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeMethods.WindowRect Destination, Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint destination, nint source, out nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out System.Drawing.Size size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties properties);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeMethods.WindowRect value, int size);
    [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
