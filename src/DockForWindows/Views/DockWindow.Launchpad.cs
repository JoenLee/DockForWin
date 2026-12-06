using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using DockForWindows.Services;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private LaunchpadWindow? _launchpad;
    private bool _popupPreparationQueued;
    private List<LaunchpadApp> _lastLaunchpadCatalog = new();
    private readonly AdaptiveGlassAppearance _launchpadContrast = new();
    private readonly SolidColorBrush _launchpadGlyphInk = new(Colors.White);
    private bool? _launchpadLightInk;
    private FrameworkElement? _launchpadButton;
    private DesktopDrawerWindow? _desktopDrawer;
    private RotateTransform? _drawerArrowRotation;
    private Window? _drawerOrb;
    private DockPopupGlass? _drawerOrbGlass;
    private Border? _drawerDropPanel;
    private Border? _drawerOrbButton;
    private ScaleTransform? _drawerOrbScale;
    private const double DrawerOrbDiameter = 50, DrawerOrbGap = 20;
    private double _drawerOrbPadding = 4;
    private Grid? _drawerOrbRoot;
    private readonly SolidColorBrush _drawerGlyphInk = new(Colors.White);
    private readonly AdaptiveGlassAppearance _drawerContrast = new();
    private bool? _drawerLightInk;
    private bool IsPointerOverDock => IsMouseOver || _drawerOrb?.IsMouseOver == true || _drawerDropExpanded || _desktopDrawer is { IsExpanded: true };
    private bool _drawerDropExpanded;
    private System.Windows.Threading.DispatcherTimer? _drawerDropWatch;
    private bool _orbPositionPending;
    private DockForWindows.Models.DockEdge? _drawerOrbEdge;
    internal DockForWindows.Models.DockEdge CurrentDockEdge => ViewSettings.Edge;
    internal double DrawerPanelGap => Math.Max(8, DrawerOrbDiameter / 2 + 38 - (ViewSettings.IconSize + 28) / 2);
    internal Rect DockPlateBounds => new(_surface.PointToScreen(new Point()), _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight)));
    private Rect _drawerLastDockBounds = Rect.Empty;
    internal bool IsLaunchpadOpen => _launchpad is { IsVisible: true, Dismissing: false };

    private LaunchpadWindow EnsureLaunchpadWindow()
    {
        if (_launchpad is not null) return _launchpad;
        var panel = new LaunchpadWindow(this, Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle),
            ViewSettings, _model, _launcher, _lastLaunchpadCatalog, apps => _lastLaunchpadCatalog = apps);
        _launchpad = panel;
        panel.Closed += (_, _) => { if (_launchpad == panel) _launchpad = null; QueuePopupPreparation(); };
        return panel;
    }
    private DesktopDrawerWindow EnsureDesktopDrawerWindow()
    {
        if (_desktopDrawer is not null) return _desktopDrawer;
        var drawer = new DesktopDrawerWindow(this, _drawerOrbButton!, _model.DataDirectory, _model.ShellIcons);
        _desktopDrawer = drawer;
        drawer.Closed += (_, _) => { if (_desktopDrawer == drawer) _desktopDrawer = null; SetDrawerArrow(false); QueuePopupPreparation(); };
        return drawer;
    }
    private void QueuePopupPreparation()
    {
        if (_closing || _popupPreparationQueued) return;
        _popupPreparationQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _popupPreparationQueued = false;
            if (_closing || !IsLoaded || _drawerOrbButton is null) return;
            try
            {
                if (_launchpad is null) EnsureLaunchpadWindow().PrepareForOpen();
                if (_desktopDrawer is null) EnsureDesktopDrawerWindow().PrepareForOpen();
            }
            catch (Exception ex) { _model.LogDiagnostic("Popup preparation", ex); }
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
    private void InvalidatePreparedPopups()
    {
        if (_launchpad is { IsVisible: false } launchpad) launchpad.Close();
        if (_desktopDrawer is { IsVisible: false } drawer) drawer.Close();
        QueuePopupPreparation();
    }
    private void PreparePopupBackdrops()
    {
        if (_closing || _drawerOrbButton is null) return;
        EnsureLaunchpadWindow().PrepareForOpen(backdrop: true);
        EnsureDesktopDrawerWindow().PrepareForOpen(backdrop: true);
    }
    private void ReleasePopupBackdrops()
    {
        if (IsPointerOverDock) return;
        _launchpad?.ReleasePreparedBackdrop(); _desktopDrawer?.ReleasePreparedBackdrop();
    }

    private void EnsureDesktopDrawerOrb()
    {
        if (_drawerOrb is not null) return;
        var orb = new Window { Owner = this, Title = LocalizedText.Get("桌面抽屉"),
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false,
            ShowActivated = false, Topmost = true, Width = 190 + 2 * _drawerOrbPadding, Height = 110 + 2 * _drawerOrbPadding,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000 };
        orb.SetBinding(OpacityProperty, new Binding(nameof(Opacity)) { Source = _root });
        orb.SetBinding(IsHitTestVisibleProperty, new Binding(nameof(IsHitTestVisible)) { Source = _strip });
        orb.MouseEnter += (_, _) => { _hideDelay.Stop(); if (!_fullscreenActive) SetHidden(false); };
        orb.MouseLeave += (_, _) => { if (ContextAutoHide || _fullscreenActive) _hideDelay.Start(); };
        var glass = CreatePreviewGlass(orb);
        glass.RefreshInterval = GlassFrameInterval;
        glass.BackdropUpdated += UpdateDrawerOrbContrast;
        glass.Surface.Radius = 100;
        glass.Surface.StrokeWidth = 0;
        glass.Surface.Effect = null;
        glass.Surface.Width = 50; glass.Surface.Height = 50;
        glass.Surface.HorizontalAlignment = HorizontalAlignment.Left;
        glass.Surface.VerticalAlignment = VerticalAlignment.Bottom;
        glass.Surface.SizeChanged += (_, _) =>
        {
            double height = Math.Max(50, glass.Surface.ActualHeight);
            double progress = Math.Clamp((height - 50) / 60, 0, 1);
            glass.Surface.Radius = 200 * (25 - 5 * progress) / height;
            glass.Surface.InvalidateVisual();
        };
        _drawerOrbScale = new ScaleTransform(1, 1, 25, 110 - 25);
        var root = new Grid { Background = Brushes.Transparent, Margin = new Thickness(_drawerOrbPadding),
            RenderTransform = _drawerOrbScale };
        _drawerOrbRoot = root;
        root.Children.Add(glass.Surface);
        _drawerOrbButton = (Border)CreateDesktopDrawerButton();
        _drawerOrbButton.HorizontalAlignment = HorizontalAlignment.Left;
        _drawerOrbButton.VerticalAlignment = VerticalAlignment.Bottom;
        root.Children.Add(_drawerOrbButton);
        _drawerDropPanel = new Border { Width = 180, Height = 104, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false, Margin = new Thickness(5, 0, 0, 3),
            CornerRadius = new CornerRadius(15), Padding = new Thickness(13) };
        var dropContent = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        dropContent.Children.Add(new TextBlock { Text = LocalizedText.Get("将文件拖入"), Foreground = Brushes.White,
            FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8) });
        var dropTarget = new Grid { Width = 142, Height = 35 };
        dropTarget.Children.Add(new System.Windows.Shapes.Rectangle { RadiusX = 7, RadiusY = 7,
            Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 3 } });
        dropTarget.Children.Add(new TextBlock { Text = "+", Foreground = Brushes.White, FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        dropContent.Children.Add(dropTarget);
        _drawerDropPanel.Child = dropContent;
        root.Children.Add(_drawerDropPanel);
        orb.Content = root;
        orb.AllowDrop = true;
        _drawerDropWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _drawerDropWatch.Tick += (_, _) => CheckDrawerDrop();
        orb.DragEnter += (_, e) => { if (ValidDrawerDrop(e)) { SetDrawerDropExpanded(true); e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        orb.DragOver += (_, e) => { e.Effects = ValidDrawerDrop(e) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        orb.DragLeave += (_, e) => { if (!new Rect(0, 0, 190, 110).Contains(e.GetPosition(root))) SetDrawerDropExpanded(false); };
        orb.Drop += async (_, e) =>
        {
            SetDrawerDropExpanded(false);
            if (!ValidDrawerDrop(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
            var drawer = EnsureDesktopDrawerWindow();
            if (!drawer.IsVisible) drawer.Open();
            drawer.EnsureInitialized();
            e.Effects = DragDropEffects.Copy; e.Handled = true;
            await drawer.AddFiles(paths);
        };
        orb.SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(orb)).AddHook(DrawerOrbHitTest);
        orb.Loaded += (_, _) => { PositionDesktopDrawerOrb(); glass.Start(); };
        orb.Closed += (_, _) => { _drawerDropWatch?.Stop(); glass.Dispose(); if (_drawerOrb == orb) _drawerOrb = null; _drawerDropPanel = null; _drawerOrbButton = null; };
        _drawerOrb = orb; _drawerOrbGlass = glass;
        UpdateDesktopDrawerMaterial();
        orb.Show();
        PositionDesktopDrawerOrb();
        QueuePopupPreparation();
    }

    private void UpdateDesktopDrawerMaterial()
    {
        InvalidatePreparedPopups();
        if (_drawerOrbGlass is null || _drawerOrbRoot is null) return;
        var surface = _drawerOrbGlass.Surface;
        double radius = surface.Radius;
        _drawerOrbGlass.UpdateMaterial(ViewSettings, _palette);
        surface.Radius = radius;
        surface.GlassIntensity = _surface.GlassIntensity;
        surface.ConstrainFrostToOutline = _surface.ConstrainFrostToOutline;
        surface.FusedOptics = _surface.FusedOptics;
        surface.Effect = _surface.Effect?.CloneCurrentValue();
        UpdateDrawerOrbContrast();
        _drawerOrbPadding = Math.Max(4, _palette.ShadowEnabled ? _palette.ShadowBlur + 5 : 0);
        _drawerOrbRoot.Margin = new Thickness(_drawerOrbPadding);
        ScheduleDesktopDrawerOrb();
    }

    private void UpdateDrawerOrbContrast()
    {
        if (_drawerOrbGlass is null || _drawerOrbButton is null) return;
        if (SystemParameters.HighContrast) { _drawerGlyphInk.Color = SystemColors.WindowTextColor; return; }
        double now = System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        double luminance = _drawerOrbGlass.ObserveLuminance(_drawerContrast, _drawerOrbButton, now, synchronize: true);
        bool light = AdaptiveGlassAppearance.LightIndicator(luminance, _drawerLightInk);
        _drawerLightInk = light;
        _drawerGlyphInk.Color = light ? Colors.White : Colors.Black;
    }
    private void FollowDrawerOrbLayout(object? sender, EventArgs e)
    {
        if (_drawerOrb is null || PresentationSource.FromVisual(_surface) is null) return;
        var bounds = DockPlateBounds;
        if (bounds == _drawerLastDockBounds) return;
        _drawerLastDockBounds = bounds;
        ScheduleDesktopDrawerOrb();
    }
    private void DockSlideChanged(object? sender, EventArgs e) => ScheduleDesktopDrawerOrb();
    private void ScheduleDesktopDrawerOrb()
    {
        if (_orbPositionPending || _drawerOrb is null) return;
        _orbPositionPending = true;
        Dispatcher.BeginInvoke(() => { _orbPositionPending = false; PositionDesktopDrawerOrb(); }, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void PositionDesktopDrawerOrb()
    {
        if (_drawerOrb is null || !_drawerOrb.IsVisible || PresentationSource.FromVisual(_surface) is null) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var slide = new Vector(_slide.X * dpi, _slide.Y * dpi);
        var origin = _surface.PointToScreen(new Point()) - slide;
        var far = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight)) - slide;
        int diameter = (int)Math.Round(DrawerOrbDiameter * dpi), gap = (int)Math.Round(DrawerOrbGap * dpi);
        var area = _screen.WorkingArea;
        bool side = ViewSettings.Edge != DockForWindows.Models.DockEdge.Bottom;
        bool right = ViewSettings.Edge == DockForWindows.Models.DockEdge.Right;
        if (_drawerOrbEdge != ViewSettings.Edge)
        {
            _drawerOrbEdge = ViewSettings.Edge;
            var align = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            if (_drawerOrbGlass is not null) _drawerOrbGlass.Surface.HorizontalAlignment = align;
            if (_drawerOrbButton is not null) _drawerOrbButton.HorizontalAlignment = align;
            if (_drawerDropPanel is not null)
            {
                _drawerDropPanel.HorizontalAlignment = align;
                _drawerDropPanel.Margin = right ? new Thickness(0, 0, 5, 3) : new Thickness(5, 0, 0, 3);
            }
            if (_drawerOrbScale is not null) _drawerOrbScale.CenterX = right ? 190 - 25 : 25;
            SetDrawerArrow(_desktopDrawer is { IsExpanded: true });
        }
        int x = side ? (int)Math.Round((origin.X + far.X - diameter) / 2) : (int)Math.Round(far.X) + gap;
        int y = side ? (int)Math.Round(far.Y) + gap : (int)Math.Round((origin.Y + far.Y - diameter) / 2);
        if (!side)
        {
            if (x + diameter > area.Right) x = (int)Math.Round(origin.X) - gap - diameter;
        }
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - diameter));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - diameter));        int padding = (int)Math.Round(_drawerOrbPadding * dpi);
        int hostWidth = (int)Math.Round((190 + 2 * _drawerOrbPadding) * dpi), hostHeight = (int)Math.Round((110 + 2 * _drawerOrbPadding) * dpi);
        // Keep the owned orb immediately above the Dock, rather than promoting it independently.
        if(_drawerOrb.Topmost!=Topmost)_drawerOrb.Topmost=Topmost;
        nint orbHandle=new WindowInteropHelper(_drawerOrb).Handle;
        nint previous=NativeMethods.GetWindow(new WindowInteropHelper(this).Handle,3);
        bool adjacent=previous==orbHandle;
        NativeMethods.SetWindowPos(orbHandle, adjacent?0:previous, x - padding - (right ? (int)Math.Round(140 * dpi) : 0) + (int)Math.Round(slide.X), y + diameter + padding - hostHeight + (int)Math.Round(slide.Y),
            hostWidth, hostHeight, adjacent?0x214u:0x210u);
    }

    private static bool ValidDrawerDrop(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) &&
        e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0 &&
        Array.TrueForAll(paths, path => string.Equals(System.IO.Path.GetDirectoryName(path),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), StringComparison.OrdinalIgnoreCase));

    private nint DrawerOrbHitTest(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0x84 || _drawerOrb is null) return 0;
        long packed = l.ToInt64();
        var point = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
        if (DrawerOrbContains(point)) return 0;
        handled = true;
        return new nint(-1);
    }

    private void CheckDrawerDrop()
    {
        if (!_drawerDropExpanded) { _drawerDropWatch?.Stop(); return; }
        if (((NativeMethods.GetAsyncKeyState(1) | NativeMethods.GetAsyncKeyState(2)) & 0x8000) == 0 || (NativeMethods.GetAsyncKeyState(0x1B) & 0x8000) != 0 ||
            !NativeMethods.GetCursorPos(out var cursor) || !DrawerOrbContains(new Point(cursor.X, cursor.Y)))
            SetDrawerDropExpanded(false);
    }
    private void SetDrawerDropExpanded(bool expanded)
    {
        if (_drawerDropExpanded == expanded || _drawerOrbGlass is null || _drawerDropPanel is null || _drawerOrbButton is null) return;
        _drawerDropExpanded = expanded;
        if (expanded) _drawerDropWatch?.Start(); else _drawerDropWatch?.Stop();
        SetDrawerOrbHover(false);
        var surface = _drawerOrbGlass.Surface;
        ControlMotion.To(surface, FrameworkElement.WidthProperty, expanded ? 190 : 50, speed: 1.45);
        ControlMotion.To(surface, FrameworkElement.HeightProperty, expanded ? 110 : 50, speed: 1.45);
        ControlMotion.To(_drawerDropPanel, OpacityProperty, expanded ? 1 : 0, speed: 1.45);
        ControlMotion.To(_drawerOrbButton, OpacityProperty, expanded ? 0 : 1, speed: 1.45);
    }

    internal bool DrawerOrbContains(Point point)
    {
        if (_hidden || _drawerOrb is null || !_drawerOrb.IsVisible || !_drawerOrb.IsHitTestVisible || _drawerOrbGlass is null ||
            PresentationSource.FromVisual(_drawerOrbGlass.Surface) is null) return false;
        var surface = _drawerOrbGlass.Surface;
        Point local = surface.PointFromScreen(point);
        return new Rect(surface.RenderSize).Contains(local);
    }
    private void SetDrawerOrbHover(bool hovered)
    {
        if (_drawerOrbScale is null) return;
        double scale = hovered && !_drawerDropExpanded ? 1.08 : 1;
        if (_drawerDropExpanded || !ViewSettings.Animations || _palette.ReducedMotion)
        {
            ControlMotion.Stop(_drawerOrbScale, ScaleTransform.ScaleXProperty, scale);
            ControlMotion.Stop(_drawerOrbScale, ScaleTransform.ScaleYProperty, scale);
            return;
        }
        ControlMotion.To(_drawerOrbScale, ScaleTransform.ScaleXProperty, scale, speed: 2);
        ControlMotion.To(_drawerOrbScale, ScaleTransform.ScaleYProperty, scale, speed: 2);
    }
    private FrameworkElement CreateDesktopDrawerButton()
    {
        var button = new Border { Width = 50, Height = 50,
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = LocalizedText.Get("桌面抽屉") };
        DockStrip.SetIsMagnifiable(button, false);
        button.MouseEnter += (_, _) => { SetDrawerOrbHover(true); EnsureDesktopDrawerWindow().PrepareForOpen(backdrop: true); };
        button.MouseLeave += (_, _) => { SetDrawerOrbHover(false); Dispatcher.BeginInvoke(ReleasePopupBackdrops, System.Windows.Threading.DispatcherPriority.Background); };
        _drawerArrowRotation = new RotateTransform(DrawerArrowAngle(_desktopDrawer is { IsExpanded: true }));
        button.Child = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 1,8 L 11,1 L 21,8"), Stroke = _drawerGlyphInk,
            StrokeThickness = 2.8, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 22, Height = 10, Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = _drawerArrowRotation,
            IsHitTestVisible = false
        };
        button.MouseLeftButtonUp += (_, e) =>
        {
            if (_desktopDrawer is { IsVisible: true } open) open.SetOpen(!open.IsExpanded);
            else
            {
                EnsureDesktopDrawerWindow().Open();
            }
            e.Handled = true;
        };
        return button;
    }

    private double DrawerArrowAngle(bool expanded)
    {
        double angle = ViewSettings.Edge switch { DockForWindows.Models.DockEdge.Left => 90, DockForWindows.Models.DockEdge.Right => -90, _ => 0 };
        return angle + (expanded ? 180 : 0);
    }

    internal void SetDrawerArrow(bool expanded)
    {
        if (_drawerArrowRotation is null) return;
        double angle = DrawerArrowAngle(expanded);
        if (!ViewSettings.Animations || _palette.ReducedMotion) ControlMotion.Stop(_drawerArrowRotation, RotateTransform.AngleProperty, angle);
        else ControlMotion.To(_drawerArrowRotation, RotateTransform.AngleProperty, angle, speed: 1.35);
    }
    private FrameworkElement CreateLaunchpadButton()
    {
        var button = new Border
        {
            Width = ViewSettings.IconSize + 12,
            Height = ViewSettings.IconSize + 12,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            ToolTip = LocalizedText.Get("启动台")
        };
        _launchpadButton = button;
        DockStrip.SetIsMagnifiable(button, false);
        var canvas = new Canvas { Width = button.Width, Height = button.Height, IsHitTestVisible = false };
        double glyphSize = ViewSettings.IconSize * .75;
        var cells = new UniformGrid
        {
            Rows = 3,
            Columns = 3,
            Width = glyphSize,
            Height = glyphSize,
            IsHitTestVisible = false
        };
        for (int i = 0; i < 9; i++)
            cells.Children.Add(new Border
            {
                Background = _launchpadGlyphInk,
                CornerRadius = new CornerRadius(2.5),
                Margin = new Thickness(1.5)
            });
        Canvas.SetLeft(cells, 6 + (ViewSettings.IconSize - glyphSize) / 2);
        Canvas.SetTop(cells, (ViewSettings.Edge == DockForWindows.Models.DockEdge.Bottom ? 3 : 6) + (ViewSettings.IconSize - glyphSize) / 2);
        canvas.Children.Add(cells);
        button.Child = canvas;
        button.MouseEnter += (_, _) => EnsureLaunchpadWindow().PrepareForOpen(backdrop: true);
        button.MouseLeave += (_, _) => Dispatcher.BeginInvoke(ReleasePopupBackdrops, System.Windows.Threading.DispatcherPriority.Background);
        button.MouseLeftButtonUp += (_, e) => { ToggleLaunchpad(); e.Handled = true; };
        return button;
    }

    private void UpdateLaunchpadIconContrast(BitmapSource frame, Rect bounds, double seconds)
    {
        if (_launchpadButton is not { IsVisible: true } button || PresentationSource.FromVisual(button) is null) return;
        var point = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
        var region = new Int32Rect((int)(point.X - bounds.X - 8), (int)(point.Y - bounds.Y - 8), 16, 16);
        _launchpadContrast.Observe(frame, region, seconds);
        bool light = AdaptiveGlassAppearance.LightIndicator(_launchpadContrast.Luminance, _launchpadLightInk);
        if (_launchpadLightInk == light) return;
        _launchpadLightInk = light;
        _launchpadGlyphInk.Color = light ? Colors.White : Color.FromRgb(24, 26, 30);
    }

    internal void ToggleLaunchpad()
    {
        if (_launchpad is { IsVisible: true } current) { current.SetOpen(false); return; }
        CloseWindowPreviews();
        EnsureLaunchpadWindow().Open();
    }
    internal bool LaunchpadButtonContains(Point point)
    {
        if (_launchpadButton is not { IsVisible: true } button || PresentationSource.FromVisual(button) is null) return false;
        return new Rect(button.PointToScreen(new Point()), button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight))).Contains(point);
    }
}
