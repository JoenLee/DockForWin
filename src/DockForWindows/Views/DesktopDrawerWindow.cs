using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Services;
using DockForWindows.Models;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;

namespace DockForWindows.Views;

// The drawer is a view over desktop paths. A hidden attribute controls Explorer's icon visibility;
// neither the file nor its parent directory is moved or copied.
internal sealed class DesktopDrawerWindow : Window
{
    private sealed class DrawerState
    {
        public bool Initialized { get; set; }
        public List<string> Paths { get; set; } = new();
        public Dictionary<string, FileAttributes> OriginalAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public double Width { get; set; } = 480;
        public double Height { get; set; } = 430;
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativeMethods.Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(uint eventId, uint flags, string path, nint reserved);
    private CancellationTokenSource _iconLoads = new();
    private readonly FrameworkElement _anchor;
    private readonly DockEdge _edge;
    private readonly DockWindow _owner;
    private readonly IconService _icons;
    private readonly string _desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private readonly string _statePath;
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileAttributes> _originalAttributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _items = new() { Margin = new Thickness(10, 12, 10, 28) };
    private readonly TextBox _fileSearch = new();
    private readonly TextBlock _status = new() { Foreground = Brushes.White, Margin = new Thickness(18, 0, 18, 12) };
    private readonly TextBlock _title = new() { Foreground = Brushes.White, FontSize = 16,
        FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(20, 17, 20, 12) };
    private readonly DockPopupGlass _glass;
    private readonly ListScrollMotion _scrollMotion;
    private readonly ScrollViewer _fileViewport;
    private readonly double _cornerRadius;
    private readonly Grid _panel = new() { Background = Brushes.Transparent,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<UIElement, Point> _itemPositions = new();
    private readonly HashSet<string> _selection = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, StackPanel> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<StackPanel> _entranceTiles = new();
    private readonly Canvas _marqueeLayer = new() { IsHitTestVisible = false };
    private readonly System.Windows.Shapes.Rectangle _marquee = new() { Visibility = Visibility.Collapsed,
        Stroke = Brushes.White, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 },
        Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) };
    private Point _selectionStart;
    private readonly HashSet<string> _marqueeBaseSelection = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Brush SelectedTileBrush = new SolidColorBrush(Color.FromArgb(75, 255, 255, 255));
    private bool _selecting;
    private StackPanel? _pressedTile;
    private Point _tileOrigin;
    private bool _tileSelectOnly, _tileDragging;
    private Popup? _dragGhost;
    private int _transfers;
    private readonly HashSet<string> _arriving = new(StringComparer.OrdinalIgnoreCase);
    private readonly ScaleTransform _scale = new(.94, .94);
    private readonly TranslateTransform _shift = new(0, 18);
    private readonly FileSystemWatcher _watcher;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private OutsideClickWatcher? _outside;
    private readonly Border _resizeGrip = new() { Width = 36, Height = 36, Background = Brushes.Transparent,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Cursor = Cursors.SizeNWSE, Margin = new Thickness(2) };
    private bool _sizing;
    private bool _resizeAnimating;
    private long _resizeTick;
    private double _targetWidth, _targetHeight, _widthVelocity, _heightVelocity;
    private Point _resizePointer;
    private int _resizeRight, _resizeLeft;
    private double _resizeStartWidth;
    private bool _closed;
    private bool _prepared, _preparing, _interactive;
    private bool _contentsPrepared;
    private bool _initialized;
    private bool _revealed;
    private bool _entrancePlayed;
    private bool _gripGeometryReady;
    private DispatcherTimer? _revealFallback;
    private static readonly (double Width, double Height)[] Sizes = [(240, 720), (440, 720), (640, 720), (840, 720)];
    internal bool IsExpanded { get; private set; }

    internal DesktopDrawerWindow(DockWindow owner, FrameworkElement anchor, string dataDirectory, IconService icons)
    {
        Owner = owner; _owner = owner; _edge = owner.CurrentDockEdge; _anchor = anchor; _icons = icons; _statePath = Path.Combine(dataDirectory, "desktop-drawer.json");
        _panel.Width = 440; _panel.Height = 720;
        try
        {
            var saved = JsonSerializer.Deserialize<DrawerState>(File.ReadAllText(_statePath));
            if (saved is not null)
            {
                var size = NearestSize(saved.Width); _panel.Width = size.Width;
                if (saved.Initialized) foreach (string path in saved.Paths) _paths.Add(path);
            }
        }
        catch (Exception) { }
        Title = LocalizedText.Get("桌面抽屉"); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false;
        Topmost = true; Opacity = 0; WindowStartupLocation = WindowStartupLocation.Manual;
        _glass = owner.CreatePreviewGlass(this);
        _glass.Surface.Radius = Math.Min(16, _glass.Surface.Radius);
        _cornerRadius = Sizes.Max(size => Math.Min(size.Width, size.Height)) * _glass.Surface.Radius / 200;
        _glass.Surface.CornerExponent = 3 - Math.Pow(_glass.Surface.Radius / 100, 8);
        _glass.AdaptiveFramePacing = true;
        _glass.SeedFromScreenOnStart = true;
        _glass.Surface.FusedOptics = true;
        _glass.Surface.ScreenAlignedBackdrop = true;
        UpdateResizeGrip();
        _glass.Surface.Effect = null;
        var root = new Grid();
        _panel.Children.Add(_glass.Surface);
        var body = new DockPanel();
        body.RenderTransformOrigin = _edge switch { DockEdge.Left => new Point(0, .5), DockEdge.Right => new Point(1, .5), _ => new Point(.5, 1) };
        _shift.X = _edge == DockEdge.Left ? -18 : _edge == DockEdge.Right ? 18 : 0;
        _shift.Y = _edge == DockEdge.Bottom ? 18 : 0;
        if (_edge == DockEdge.Left)
        {
            _panel.HorizontalAlignment = HorizontalAlignment.Left;
            _resizeGrip.HorizontalAlignment = HorizontalAlignment.Right;
            _resizeGrip.RenderTransformOrigin = new Point(.5, .5);
            _resizeGrip.RenderTransform = new ScaleTransform(-1, 1);
        }
        var motion = new TransformGroup(); motion.Children.Add(_scale); motion.Children.Add(_shift); body.RenderTransform = motion;
        _title.Text = LocalizedText.Get("桌面抽屉");
        DockPanel.SetDock(_title, Dock.Top); body.Children.Add(_title);
        _fileSearch.Background = Brushes.Transparent; _fileSearch.BorderThickness = new Thickness();
        _fileSearch.Foreground = _fileSearch.CaretBrush = Brushes.White; _fileSearch.FontSize = 12;
        _fileSearch.VerticalContentAlignment = VerticalAlignment.Center; _fileSearch.Padding = new Thickness();
        AutomationProperties.SetAutomationId(_fileSearch, "drawer-file-search");
        AutomationProperties.SetName(_fileSearch, LocalizedText.Get("搜索文件名或后缀"));
        var searchField = new Grid();
        var searchHint = new TextBlock { Text = LocalizedText.Get("搜索文件名或后缀"), Foreground = Brushes.White,
            Opacity = .65, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        searchField.Children.Add(_fileSearch); searchField.Children.Add(searchHint);
        var searchRow = new DockPanel();
        var searchIcon = new TextBlock { Text = "\uE721", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(searchIcon, Dock.Left); searchRow.Children.Add(searchIcon); searchRow.Children.Add(searchField);
        var searchBar = new Border { Height = 32, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.FromArgb(58, 255, 255, 255)), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(18, 0, 18, 8), Child = searchRow };
        DockPanel.SetDock(searchBar, Dock.Top); body.Children.Add(searchBar);
        var scroll = new ScrollViewer { Content = _items, Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(8, 0, 8, 18),
            OpacityMask = new LinearGradientBrush(new GradientStopCollection {
                new(Colors.Transparent, 0), new(Colors.Black, .045), new(Colors.Black, .93),
                new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, 1)) };
        var overscroll = new TranslateTransform();
        _fileViewport = scroll;
        _fileSearch.TextChanged += (_, _) =>
        {
            searchHint.Visibility = _fileSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_initialized || _closed) return;
            FinishMarquee(); _selection.Clear(); _fileViewport.ScrollToTop(); Reload();
        };

        _items.RenderTransform = overscroll;
        _scrollMotion = new ListScrollMotion(scroll, overscroll);
        scroll.PreviewMouseWheel += (_, e) => { if (_selecting) { e.Handled = true; return; } if (e.Delta != 0) { _scrollMotion.Scroll(e.Delta); e.Handled = true; } };
        body.Children.Add(scroll);
        _panel.Children.Add(body); root.Children.Add(_panel); Content = root;
        _marqueeLayer.Children.Add(_marquee); _panel.Children.Add(_marqueeLayer);
        _fileViewport.PreviewMouseLeftButtonDown += BeginMarquee;
        _fileViewport.PreviewMouseMove += MoveMarquee;
        _fileViewport.PreviewMouseLeftButtonUp += EndMarquee;
        _fileViewport.LostMouseCapture += (_, _) => { if (Mouse.Captured != _fileViewport) FinishMarquee(); };
        _items.LayoutUpdated += AnimateItemReflow;
        _resizeGrip.Child = new System.Windows.Shapes.Path
        {
            Stroke = Brushes.White, Opacity = .35,
            StrokeThickness = 4.5, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, IsHitTestVisible = false
        };
        UpdateResizeGrip();
        _panel.Children.Add(_resizeGrip);
        _resizeGrip.PreviewMouseLeftButtonDown += BeginResize;
        _resizeGrip.PreviewMouseMove += ResizeMove;
        _resizeGrip.PreviewMouseLeftButtonUp += EndResize;
        _resizeGrip.LostMouseCapture += (_, _) => { if (_sizing) EndResize(null, null!); };
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += OnDrop;
        _refresh.Tick += (_, _) => { _refresh.Stop(); if (!_closed) Reload(); };
        _watcher = new FileSystemWatcher(_desktop) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes,
            EnableRaisingEvents = false };
        _watcher.Changed += Changed; _watcher.Created += Changed; _watcher.Deleted += Changed; _watcher.Renamed += Changed;
        SourceInitialized += (_, _) =>
        {
            Position();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(HitTest);
        };
        _glass.FirstFrameReady += Reveal;
        Loaded += (_, _) => StartOpen();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (_fileSearch.Text.Length > 0) _fileSearch.Clear(); else SetOpen(false); e.Handled = true; } };
        Closed += (_, _) => { FinishMarquee(); _scrollMotion.Stop(); _closed = true; _iconLoads.Cancel(); _iconLoads.Dispose(); _revealFallback?.Stop(); _outside?.Dispose(); StopResize(); _refresh.Stop(); _watcher.Dispose(); _glass.Dispose(); };
    }

    private static (double Width, double Height) NearestSize(double width) =>
        Sizes.MinBy(size => Math.Abs(size.Width - width));

    private void StartOpen()
    {
        if (_closed || _preparing || !IsVisible || _interactive) return;
        _interactive = true; IsExpanded = true; _owner.SetDrawerArrow(true); _watcher.EnableRaisingEvents = true;
        _revealFallback = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _revealFallback.Tick += (_, _) => Reveal();
        _glass.Start();
        if (_glass.HasBackdrop || !_glass.RequiresBackdrop) Reveal();
        if (!_revealed) _revealFallback.Start();
        _outside = new OutsideClickWatcher(Dispatcher, point =>
        {
            if (!_closed && !_sizing && IsExpanded && !_owner.DrawerOrbContains(point) && !PanelContains(point)) SetOpen(false);
        });
    }
    internal void Open() { PrepareForOpen(backdrop: true); Show(); StartOpen(); }

    private void Reveal()
    {
        if (_closed || _revealed || !IsLoaded || !IsVisible || _preparing) return;
        _revealed = true;
        _revealFallback?.Stop();
        SetOpen(true);
        AnimateEntrance();
    }

    private void AnimateEntrance()
    {
        if (_entrancePlayed || !_revealed || _entranceTiles.Count == 0) return;
        _entrancePlayed = true;
        for (int i = 0; i < _entranceTiles.Count; i++)
        {
            var tile = _entranceTiles[i];
            double delay = Math.Min(.42, (i / Math.Max(1, (int)Math.Round(_panel.Width / 100))) * .055);
            ControlMotion.To(tile, OpacityProperty, 1, speed: 1.4, delay: delay);
            if (tile.RenderTransform is TranslateTransform shift)
                ControlMotion.To(shift, TranslateTransform.YProperty, 0, speed: 1.25, delay: delay, damping: .68);
        }
    }

    private bool PanelContains(Point point)
    {
        if (PresentationSource.FromVisual(_panel) is null) return false;
        var a = _panel.PointToScreen(new Point());
        var b = _panel.PointToScreen(new Point(_panel.ActualWidth, _panel.ActualHeight));
        return point.X >= a.X && point.X < b.X && point.Y >= a.Y && point.Y < b.Y;
    }

    private nint HitTest(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0x84 || _sizing || !IsExpanded || PresentationSource.FromVisual(_panel) is null) return 0;
        long packed = l.ToInt64();
        var point = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
        if (PanelContains(point)) return 0;
        handled = true;
        return new nint(-1); // HTTRANSPARENT: the fixed host does not block the desktop around the panel.
    }

    internal void SetOpen(bool expanded)
    {
        if (_closed) return;
        if (!expanded) _scrollMotion.Stop();
        IsExpanded = expanded;
        _owner.SetDrawerArrow(expanded);
        const double speed = 1.1;
        ControlMotion.To(this, OpacityProperty, expanded ? 1 : 0, speed: speed,
            completed: () =>
            {
                if (_closed) return;
                if (!IsExpanded) Close();
                else if (!_initialized)
                {
                    var previous = _paths.ToArray(); EnsureInitialized();
                    if (!_contentsPrepared || !_paths.SetEquals(previous)) Reload();
                }
            });
        ControlMotion.To(_scale, ScaleTransform.ScaleXProperty, expanded ? 1 : .94, speed: speed);
        ControlMotion.To(_scale, ScaleTransform.ScaleYProperty, expanded ? 1 : .94, speed: speed);
        ControlMotion.To(_shift, TranslateTransform.XProperty, expanded ? 0 : _edge == DockEdge.Left ? -18 : _edge == DockEdge.Right ? 18 : 0, speed: speed);
        ControlMotion.To(_shift, TranslateTransform.YProperty, expanded || _edge != DockEdge.Bottom ? 0 : 18, speed: speed);
    }

    internal void PrepareForOpen(bool backdrop = false)
    {
        if (IsVisible) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.GetWindowRect(handle, out var before); Position();
        if (NativeMethods.GetWindowRect(handle, out var after) && !before.Equals(after)) _glass.ReleasePreparedBackdrop();
        if (!_prepared)
        {
            _preparing = true; ShowActivated = false;
            Reload(); _contentsPrepared = true; _watcher.EnableRaisingEvents = true;
            Show(); UpdateLayout(); Hide();
            ShowActivated = true; _preparing = false; _prepared = true;
        }
        if (backdrop) _glass.PrepareBackdrop();
    }
    internal void ReleasePreparedBackdrop() => _glass.ReleasePreparedBackdrop();

    private void Position()
    {
        var dock = _owner.DockPlateBounds;
        var anchor = new Rect(_anchor.PointToScreen(new Point()), _anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(dock.X + dock.Width / 2), (int)(dock.Y + dock.Height / 2))).WorkingArea;
        double dpi = VisualTreeHelper.GetDpi(_anchor).DpiScaleX, margin = 8 * dpi, gap = _owner.DrawerPanelGap * dpi;
        double near = _edge == DockEdge.Left ? dock.Right + gap : _edge == DockEdge.Right ? dock.Left - gap : Math.Min(anchor.Right, area.Right - margin);
        double availableWidth = _edge == DockEdge.Left ? area.Right - margin - near : near - area.Left - margin;
        Width = Math.Max(1, Math.Min(840, availableWidth / dpi));
        double bottom = _edge == DockEdge.Bottom ? dock.Top - gap : Math.Min(anchor.Bottom, area.Bottom - margin);
        double availableHeight = _edge == DockEdge.Bottom ? bottom - area.Top - margin : area.Height - 2 * margin;
        Height = Math.Max(1, Math.Min(780, availableHeight / dpi));
        var fitted = Sizes.LastOrDefault(size => size.Width <= Width);
        if (fitted.Width == 0) fitted = Sizes[0];
        var chosen = NearestSize(_panel.Width);
        if (chosen.Width > Width) chosen = fitted;
        _panel.Width = Math.Min(chosen.Width, Width);
        _panel.Height = Math.Min(720, Height);
        _items.Width = Math.Max(1, _panel.Width - 40);
        UpdateResizeGrip();
        int width = (int)Math.Round(Width * dpi), height = (int)Math.Round(Height * dpi);
        int x = (int)Math.Round(_edge == DockEdge.Left ? near : near - width);
        int y = (int)Math.Clamp(bottom - height, area.Top + margin, Math.Max(area.Top + margin, area.Bottom - height - margin));
        NativeMethods.SetWindowPos(new WindowInteropHelper(this).Handle, -1, x, y, width, height, 0x10);
    }
    private void BeginResize(object sender, MouseButtonEventArgs e)
    {
        if (!NativeMethods.GetCursorPos(out var cursor) || PresentationSource.FromVisual(_panel) is null) return;
        _sizing = true;
        _resizePointer = new Point(cursor.X, cursor.Y);
        var far = _panel.PointToScreen(new Point(_panel.ActualWidth, _panel.ActualHeight));
        _resizeLeft = (int)Math.Round(_panel.PointToScreen(new Point()).X);
        _resizeRight = (int)Math.Round(far.X);
        _resizeStartWidth = _targetWidth = _panel.Width; _targetHeight = _panel.Height;
        _resizeGrip.CaptureMouse();
        if (!_resizeAnimating)
        {
            _resizeAnimating = true; _resizeTick = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += ResizeFrame;
        }
        e.Handled = true;
    }

    private void ResizeMove(object sender, MouseEventArgs e)
    {
        if (!_sizing || !NativeMethods.GetCursorPos(out var cursor)) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cursor.X, cursor.Y)).WorkingArea;
        var candidateWidth = _resizeStartWidth + (_edge == DockEdge.Left ? cursor.X - _resizePointer.X : _resizePointer.X - cursor.X) / dpi;
        var available = Sizes.Where(size => size.Width <= Width &&
            size.Width <= (_edge == DockEdge.Left ? area.Right - _resizeLeft - 8 * dpi : _resizeRight - area.Left - 8 * dpi) / dpi).ToArray();
        var tier = available.Length == 0 ? Sizes[0] : available.MinBy(size => Math.Abs(size.Width - candidateWidth));
        if (tier.Width > _targetWidth && candidateWidth < (_targetWidth + tier.Width) / 2 + 18) return;
        if (tier.Width < _targetWidth && candidateWidth > (_targetWidth + tier.Width) / 2 - 18) return;
        _targetWidth = tier.Width; _targetHeight = Math.Min(720, Height);
        _items.Width = tier.Width - 40;
        e.Handled = true;
    }

    private void EndResize(object? sender, MouseButtonEventArgs e)
    {
        if (!_sizing) return;
        _sizing = false;
        _resizeGrip.ReleaseMouseCapture();
        if (e is not null) e.Handled = true;
    }

    private void ResizeFrame(object? sender, EventArgs e)
    {
        if (_closed) { StopResize(); return; }
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _resizeTick) / (double)Stopwatch.Frequency, 0, .05);
        _resizeTick = now;
        double width = _panel.Width, height = _panel.Height;
        Spring(ref width, ref _widthVelocity, _targetWidth, dt);
        Spring(ref height, ref _heightVelocity, _targetHeight, dt);
        _panel.Width = width; _panel.Height = height;
        UpdateResizeGrip();
        if (!_sizing && Math.Abs(width - _targetWidth) < .25 && Math.Abs(height - _targetHeight) < .25 &&
            Math.Abs(_widthVelocity) < 2 && Math.Abs(_heightVelocity) < 2)
        {
            _panel.Width = _targetWidth; _panel.Height = _targetHeight;
            StopResize(); Save();
        }
    }

    private static void Spring(ref double value, ref double velocity, double target, double dt)
    {
        double omega = 2 * Math.PI / .44, offset = value - target, b = velocity + omega * offset;
        double decay = Math.Exp(-omega * dt);
        value = target + (offset + b * dt) * decay;
        velocity = (velocity - omega * b * dt) * decay;
    }

    private void StopResize()
    {
        if (_resizeAnimating) CompositionTarget.Rendering -= ResizeFrame;
        _resizeAnimating = false;
        _sizing = false;
        if (_resizeGrip.IsMouseCaptured) _resizeGrip.ReleaseMouseCapture();
    }

    private void UpdateResizeGrip()
    {
        _glass.Surface.Radius = 200 * _cornerRadius / Math.Max(1, Math.Min(_panel.Width, _panel.Height));
        _resizeGrip.Width = _resizeGrip.Height = 44;
        if (!_gripGeometryReady && _resizeGrip.Child is System.Windows.Shapes.Path path)
        {
            // Counterclockwise angles use Y-up; remove the grip's existing 2-DIP margin.
            const double arcRadius = 26, center = 38 - 2;
            static Point At(double degrees)
            {
                double angle = degrees * Math.PI / 180;
                return new Point(center + arcRadius * Math.Cos(angle), center - arcRadius * Math.Sin(angle));
            }
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(At(100), false, false);
                context.ArcTo(At(170), new Size(arcRadius, arcRadius), 0, false,
                    SweepDirection.Counterclockwise, true, false);
            }
            geometry.Freeze();
            path.Data = geometry;
            _gripGeometryReady = true;
        }
        _glass.Surface.InvalidateVisual();
    }

    private void Changed(object sender, FileSystemEventArgs e)
    {
        if (_closed) return;
        Dispatcher.BeginInvoke(() => { if (!_closed) { _iconCache.Remove(e.FullPath); if (e is RenamedEventArgs renamed) _iconCache.Remove(renamed.OldFullPath); _refresh.Stop(); if (!_interactive) { _iconLoads.Cancel(); _contentsPrepared = false; return; } if (_transfers == 0) _refresh.Start(); } });
    }

    private void Save()
    {
        string temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new DrawerState { Initialized = true, Paths = _paths.Order().ToList(), OriginalAttributes = _originalAttributes,
            Width = _panel.Width, Height = _panel.Height }));
        File.Move(temporary, _statePath, true);
    }

    private void Initialize()
    {
        DrawerState state;
        try { state = File.Exists(_statePath) ? JsonSerializer.Deserialize<DrawerState>(File.ReadAllText(_statePath)) ?? new() : new(); }
        catch (Exception) { state = new(); }
        _paths.Clear(); _originalAttributes.Clear();
        foreach (string path in state.Paths.Where(path => File.Exists(path) || Directory.Exists(path))) _paths.Add(path);
        foreach (var item in state.OriginalAttributes) _originalAttributes[item.Key] = item.Value;
        if (!state.Initialized)
        {
            int failed = 0;
            foreach (string path in Directory.EnumerateFileSystemEntries(_desktop))
            {
                if (Path.GetFileName(path).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    _paths.Add(path);
                    _originalAttributes[path] = attributes;
                }
                catch (Exception) { failed++; }
            }
            Save(); // Record exact original attributes before changing any desktop item.
            foreach (string path in _paths.ToArray())
                try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden | FileAttributes.System); }
                catch (Exception) { _paths.Remove(path); _originalAttributes.Remove(path); failed++; }
            _status.Text = failed == 0 ? LocalizedText.Get("文件仍在桌面原路径；拖出图标可恢复显示")
                : LocalizedText.Format($"{failed} 个项目无法隐藏，仍显示在桌面");
            Save();
        }
        else
        {
            foreach (string path in _paths)
                try
                {
                    var attributes = File.GetAttributes(path);
                    var hidden = attributes | FileAttributes.Hidden | FileAttributes.System;
                    if (attributes != hidden) File.SetAttributes(path, hidden);
                }
                catch (Exception) { }
            _status.Text = LocalizedText.Get("文件仍在桌面原路径；拖出图标可恢复显示");
        }
    }

    internal void EnsureInitialized()
    {
        if (_initialized) return;
        Initialize();
        _initialized = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Effects = DragDropEffects.Copy; e.Handled = true;
        EnsureInitialized();
        await AddFiles(paths);
    }

    internal async Task AddFiles(string[] paths)
    {
        if (_closed) return;
        _transfers++; _refresh.Stop();
        NativeMethods.GetCursorPos(out var cursor);
        var accepted = new List<string>();
        try
        {
            int failed = 0;
            foreach (string path in paths)
            {
                if (!string.Equals(Path.GetDirectoryName(path), _desktop, StringComparison.OrdinalIgnoreCase)) { failed++; continue; }
                bool wasKnown = _paths.Contains(path);
                try
                {
                    var attributes = File.GetAttributes(path);
                    if (!_paths.Contains(path)) { _originalAttributes[path] = attributes; _paths.Add(path); Save(); }
                    File.SetAttributes(path, attributes | FileAttributes.Hidden | FileAttributes.System);
                    SHChangeNotify(0x2000, 0x0005, path, 0);
                    accepted.Add(path); _arriving.Add(path);
                }
                catch (Exception) { if (!wasKnown) { _paths.Remove(path); _originalAttributes.Remove(path); } failed++; }
            }
            if (failed > 0) _status.Text = LocalizedText.Format($"{failed} 个项目未收纳：只能拖入桌面原有文件");
            Save(); SHChangeNotify(0x1000, 0x0005, _desktop, 0);
            if (accepted.Count > 0 && !_closed)
            {
                var source = _iconCache.TryGetValue(accepted[0], out var cached) ? cached : await LoadVisual(accepted[0], Directory.Exists(accepted[0]));
                if (!_closed)
                {
                    var target = _anchor.PointToScreen(new Point(_anchor.ActualWidth / 2, _anchor.ActualHeight / 2));
                    await DrawerTransferAnimation.Play(this, source, new Point(cursor.X, cursor.Y), target, true);
                }
            }
        }
        catch (Exception ex) { if (!_closed) _title.ToolTip = ex.Message; }
        finally { _transfers--; if (!_closed && _transfers == 0) Reload(); }
    }
    private void AnimateItemReflow(object? sender, EventArgs e)
    {
        foreach (UIElement item in _tiles.Values)
        {
            if (item.RenderTransform is not TranslateTransform offset) continue;
            Point rendered = item.TranslatePoint(new Point(), _items);
            var layout = new Point(rendered.X - offset.X, rendered.Y - offset.Y);
            if (_resizeAnimating && _itemPositions.TryGetValue(item, out var previous) &&
                (layout - previous).Length > .5)
            {
                double fromX = previous.X + offset.X - layout.X;
                double fromY = previous.Y + offset.Y - layout.Y;
                ControlMotion.Stop(offset, TranslateTransform.XProperty, fromX);
                ControlMotion.Stop(offset, TranslateTransform.YProperty, fromY);
                ControlMotion.To(offset, TranslateTransform.XProperty, 0, speed: 1.1, damping: .82);
                ControlMotion.To(offset, TranslateTransform.YProperty, 0, speed: 1.1, damping: .82);
            }
            _itemPositions[item] = layout;
        }
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var item in _tiles)
            item.Value.Background = _selection.Contains(item.Key) ? SelectedTileBrush : Brushes.Transparent;
    }

    private void SelectTile(string path, bool additive)
    {
        if (!additive && _selection.Contains(path)) return;
        if (!additive) _selection.Clear();
        if (additive && !_selection.Add(path)) _selection.Remove(path);
        else _selection.Add(path);
        UpdateSelectionVisuals();
    }

    private void BeginMarquee(object sender, MouseButtonEventArgs e)
    {
        for (DependencyObject? node = e.OriginalSource as DependencyObject; node is not null && node != _fileViewport;
             node = node is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(node))
            if (node is StackPanel { Tag: string path } tile)
            {
                _tileSelectOnly = (Keyboard.Modifiers & ModifierKeys.Control) != 0; _tileDragging = false;
                SelectTile(path, _tileSelectOnly); _pressedTile = tile; _tileOrigin = e.GetPosition(tile);
                Mouse.Capture(_fileViewport); e.Handled = true; return;
            }
        BeginMarqueeSelection(e.GetPosition(_panel), (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        Mouse.Capture(_fileViewport);
        e.Handled = true;
    }

    private void BeginMarqueeSelection(Point start, bool additive)
    {
        _scrollMotion.Stop();
        _marqueeBaseSelection.Clear();
        if (additive) _marqueeBaseSelection.UnionWith(_selection);
        _selection.Clear(); _selection.UnionWith(_marqueeBaseSelection);
        _selectionStart = start; _selecting = true;
        _marquee.Width = _marquee.Height = 0;
        _marquee.Visibility = Visibility.Collapsed;
        UpdateSelectionVisuals();
    }

    private void MoveMarquee(object sender, MouseEventArgs e)
    {
        if (_pressedTile is not null) { MoveTileDrag(e); return; }
        if (!_selecting) return;
        UpdateMarqueeSelection(e.GetPosition(_panel));
        e.Handled = true;
    }

    private void UpdateMarqueeSelection(Point current)
    {
        var viewport = _fileViewport.TransformToAncestor(_panel).TransformBounds(new Rect(_fileViewport.RenderSize));
        current = new Point(Math.Clamp(current.X, viewport.Left, viewport.Right), Math.Clamp(current.Y, viewport.Top, viewport.Bottom));
        var rect = Rect.Intersect(new Rect(_selectionStart, current), viewport);
        if (rect.IsEmpty) return;
        Canvas.SetLeft(_marquee, rect.Left); Canvas.SetTop(_marquee, rect.Top);
        _marquee.Width = rect.Width; _marquee.Height = rect.Height;
        _marquee.Visibility = rect.Width > 2 || rect.Height > 2 ? Visibility.Visible : Visibility.Collapsed;
        _selection.Clear(); _selection.UnionWith(_marqueeBaseSelection);
        foreach (var item in _tiles)
        {
            var bounds = item.Value.TransformToAncestor(_panel).TransformBounds(new Rect(item.Value.RenderSize));
            bounds.Intersect(viewport);
            if (!bounds.IsEmpty && rect.IntersectsWith(bounds)) _selection.Add(item.Key);
        }
        UpdateSelectionVisuals();
    }

    private async void EndMarquee(object sender, MouseButtonEventArgs e)
    {
        if (_pressedTile is { Tag: string path } tile)
        {
            bool dragging = _tileDragging, selectOnly = _tileSelectOnly;
            var icon = (Image)((StackPanel)tile.Children[0]).Children[0];
            var lift = (TranslateTransform)icon.RenderTransform;
            FinishMarquee(); e.Handled = true;
            if (dragging) await RestoreSelection();
            else if (!selectOnly && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                ControlMotion.To(lift, TranslateTransform.YProperty, -10, speed: 1.9,
                    completed: () => ControlMotion.To(lift, TranslateTransform.YProperty, 0, speed: 1.5));
                await Task.Delay(90);
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
                catch (Exception ex) { _status.Text = ex.Message; _title.ToolTip = ex.Message; }
            }
            return;
        }
        if (!_selecting) return;
        FinishMarquee(); e.Handled = true;
    }

    private void MoveTileDrag(MouseEventArgs e)
    {
        if (_pressedTile is not { Tag: string path } tile || Mouse.Captured != _fileViewport || !_selection.Contains(path) ||
            e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(tile) - _tileOrigin).Length <= 6) return;
        _tileDragging = true;
        if (_dragGhost is null)
        {
            var preview = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8) };
            foreach (string selected in _selection.Take(4))
                if (_iconCache.TryGetValue(selected, out var source) && source is not null)
                    preview.Children.Add(new Image { Source = source, Width = 42, Height = 42, Margin = new Thickness(2) });
            if (_selection.Count > 1) preview.Children.Add(new TextBlock { Text = $"{_selection.Count}",
                Foreground = Brushes.White, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            _dragGhost = new Popup { Placement = PlacementMode.AbsolutePoint, AllowsTransparency = true, IsHitTestVisible = false,
                Child = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 25, 30, 38)), CornerRadius = new CornerRadius(12), Child = preview }, IsOpen = true };
        }
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            _dragGhost.HorizontalOffset = cursor.X / dpi + 14; _dragGhost.VerticalOffset = cursor.Y / dpi + 14;
        }
        e.Handled = true;
    }

    private void FinishMarquee()
    {
        _pressedTile = null; _tileDragging = false;
        _selecting = false; _marquee.Visibility = Visibility.Collapsed; _marqueeBaseSelection.Clear();
        if (_dragGhost is not null) { _dragGhost.IsOpen = false; _dragGhost = null; }
        if (Mouse.Captured == _fileViewport) Mouse.Capture(null);
    }
    private async Task RestoreSelection()
    {
        if (!OverDesktop() || !NativeMethods.GetCursorPos(out var cursor)) return;
        string[] selected = _selection.ToArray();
        if (selected.Length == 0) return;
        _transfers++; _refresh.Stop(); _scrollMotion.Stop();
        try
        {
            foreach (string path in selected)
                if (_tiles.TryGetValue(path, out var tile)) ControlMotion.To(tile, OpacityProperty, 0, speed: 2.4);
            if (_iconCache.TryGetValue(selected[0], out var source))
                await DrawerTransferAnimation.Play(this, source, new Point(cursor.X + 28, cursor.Y + 28), new Point(cursor.X, cursor.Y), false);
            var restored = new List<string>();
            foreach (string path in selected)
            {
                try
                {
                    File.SetAttributes(path, _originalAttributes.TryGetValue(path, out var original) ? original :
                        File.GetAttributes(path) & ~(FileAttributes.Hidden | FileAttributes.System));
                    SHChangeNotify(0x2000, 0x0005, path, 0);
                    _paths.Remove(path); _originalAttributes.Remove(path); _selection.Remove(path); restored.Add(path);
                }
                catch (Exception ex) { if (!_closed) _title.ToolTip = ex.Message; }
            }
            Save();
            if (restored.Count > 0)
                await _icons.RunShellAsync(() => DesktopIconPlacement.Place(restored.ToArray(), new DesktopIconPlacement.PixelPoint(cursor.X, cursor.Y)));
        }
        catch (Exception ex) { if (!_closed) { _status.Text = ex.Message; _title.ToolTip = ex.Message; } }
        finally { _transfers--; if (!_closed && _transfers == 0) Reload(); }
    }
    private static bool OverDesktop()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return false;
        nint window = GetAncestor(WindowFromPoint(cursor), 2);
        var name = new StringBuilder(80);
        NativeMethods.GetClassName(window, name, name.Capacity);
        return name.ToString() is "WorkerW" or "Progman";
    }

    private void Reload()
    {
        FinishMarquee();
        _iconLoads.Cancel(); _iconLoads.Dispose(); _iconLoads = new CancellationTokenSource();
        _scrollMotion.Stop();
        _title.ToolTip = _status.Text;
        _itemPositions.Clear();
        _items.Children.Clear();
        _tiles.Clear();
        _entranceTiles.Clear();
        var groups = _paths.Where(path => File.Exists(path) || Directory.Exists(path))
            .Where(path => DrawerFileCatalog.Matches(path, _fileSearch.Text))
            .GroupBy(path => (Category: Category(path), Format: DrawerFileCatalog.Format(path, Directory.Exists(path))))
            .OrderBy(group => DrawerFileCatalog.CategoryOrder(group.Key.Category)).ThenBy(group => group.Key.Format, StringComparer.CurrentCultureIgnoreCase);
        string? category = null; StackPanel? categorySection = null;
        foreach (var group in groups)
        {
            if (category != group.Key.Category)
            {
                category = group.Key.Category; categorySection = new StackPanel();
                categorySection.Children.Add(new TextBlock { Text = LocalizedText.Get(category), Foreground = Brushes.White, FontSize = 12,
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 12, 0, 8) });
                _items.Children.Add(categorySection);
            }
            var section = new StackPanel();
            if (group.Key.Format.Length > 0)
                section.Children.Add(new TextBlock { Text = LocalizedText.Get(group.Key.Format), Foreground = Brushes.White, Opacity = .72,
                    FontSize = 11, Margin = new Thickness(6, 4, 0, 6) });
            var row = new WrapPanel(); section.Children.Add(row); categorySection!.Children.Add(section);        foreach (string path in group.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
        {
            bool folder = Directory.Exists(path);
            var tile = new StackPanel { Width = 94, Height = 84, Margin = new Thickness(3), Cursor = Cursors.Hand,
                ToolTip = Path.GetFileName(path), Background = Brushes.Transparent };
            tile.RenderTransform = new TranslateTransform();
            tile.Tag = path;
            _tiles[path] = tile;
            var icon = new Image { Width = 48, Height = 48, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center };
            var iconLift = new TranslateTransform(); icon.RenderTransform = iconLift;
            if (_iconCache.TryGetValue(path, out var cached)) icon.Source = cached;
            else LoadIcon(icon, path, folder);
            var content = new StackPanel { Opacity = _entrancePlayed && !_arriving.Contains(path) ? 1 : 0,
                RenderTransform = new TranslateTransform(0, _entrancePlayed && !_arriving.Contains(path) ? 0 : -14) };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = Path.GetFileName(path), Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 4, 2, 0) });
            tile.Children.Add(content);
            _entranceTiles.Add(content);
            row.Children.Add(tile);
        }
        }
        foreach (string path in _arriving)
            if (_tiles.TryGetValue(path, out var tile) && tile is StackPanel panel && panel.Children[0] is StackPanel content)
            {
                ControlMotion.To(content, OpacityProperty, 1, speed: 1.6);
                if (content.RenderTransform is TranslateTransform shift) ControlMotion.To(shift, TranslateTransform.YProperty, 0, speed: 1.6);
            }
        _arriving.Clear();
        _selection.IntersectWith(_paths);
        UpdateSelectionVisuals();
        if (_items.Children.Count == 0) _items.Children.Add(new TextBlock { Text = LocalizedText.Get(_fileSearch.Text.Length > 0 ? "没有匹配的文件" : "抽屉中暂无文件"), Foreground = Brushes.White, Opacity = .7, Margin = new Thickness(8, 16, 8, 16) });
        AnimateEntrance();
    }

    private static string Category(string path) => DrawerFileCatalog.Category(path, Directory.Exists(path));

    private async Task<ImageSource> LoadVisual(string path, bool folder, CancellationToken cancellation = default)
    {
        var pin = new PinnedItem { Target = path, Name = Path.GetFileName(path), Kind = folder ? ItemKind.Folder : ItemKind.Document };
        var source = !folder && Category(path) == "图片" ? await _icons.GetThumbnailAsync(path, cancellation) : null;
        return source ?? await _icons.GetAsync(pin, cancellation: cancellation);
    }
    private async void LoadIcon(Image image, string path, bool folder)
    {
        var cancellation = _iconLoads.Token;
        try
        {
            var source = await LoadVisual(path, folder, cancellation);
            if (_closed || cancellation.IsCancellationRequested) return;
            _iconCache[path] = source;
            image.Source = source;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (Exception) { }
    }
}
