using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DockForWindows.Models;
using DockForWindows.Services;
using DockForWindows.ViewModels;
using Forms = System.Windows.Forms;

namespace DockForWindows.Views;

internal sealed partial class LaunchpadWindow : Window
{
    private readonly DockViewModel _model;
    private readonly LaunchService _launcher;
    private readonly Palette _palette;
    private readonly SolidColorBrush _ink = new(Colors.White);
    private readonly SolidColorBrush _secondaryInk = new(Colors.White);
    private readonly DockPopupGlass _glass;
    private Forms.Screen _screen;
    private readonly bool _animate;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Grid _stage = new() { Margin = new Thickness(10) };
    private readonly Grid _body = new();
    private readonly ScaleTransform _reveal = new(1.08, 1.08);
    private readonly TextBox _search = new(), _groupName = new();
    private readonly Button _viewButton;
    private readonly TextBlock _hint = new(), _message = new();
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _pages = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly ControlTemplate _buttonTemplate;
    private readonly Brush _tint;
    private List<LaunchpadApp> _apps;
    private readonly Action<List<LaunchpadApp>> _cache;
    private string _category = "all";
    private LaunchpadGroup? _group;
    private HashSet<string>? _picking;
    private bool _loaded, _closed, _reading = true, _menuVisible;
    private bool _openingStarted;
    private bool _catalogStarted;
    private bool _prepared, _preparing, _interactive;
    private string? _loadError;
    private OutsideClickWatcher? _outside;
    internal bool Dismissing { get; private set; }
    private static string T(string zh, string en) => UiText.IsEnglish ? en : zh;

    internal LaunchpadWindow(DockWindow owner, Forms.Screen screen, DockSettings settings, DockViewModel model,
        LaunchService launcher, List<LaunchpadApp> cached, Action<List<LaunchpadApp>> cache)
    {
        _listMotion = new ListScrollMotion(_listScroll, _listOverscroll);
        Owner = owner; _screen = screen; _model = model; _launcher = launcher; _apps = cached; _cache = cache;
        _palette = new(settings); _animate = settings.Animations && !_palette.ReducedMotion;
        Title = T("启动台", "Launchpad"); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual; AllowsTransparency = true; ShowInTaskbar = false;
        Topmost = true; Background = Brushes.Transparent; Foreground = _ink; FontFamily = DesignSystem.TextFont;
        _tint = _ink.Clone(); _tint.Opacity *= .105; _tint.Freeze();
        _buttonTemplate = BuildButtonTemplate();
        var material = settings.Copy();
        material.Theme = DockTheme.Glass;
        _glass = new DockPopupGlass(this, material, _palette);
        _glass.AdaptiveFramePacing = true;
        _glass.SeedFromScreenOnStart = true;
        _glass.Surface.FusedOptics = true;
        _glass.FirstFrameReady += Reveal;
        var root = new Grid { Background = Brushes.Transparent }; root.Children.Add(_stage); Content = root;
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, root) || ReferenceEquals(e.OriginalSource, _stage) || ReferenceEquals(e.OriginalSource, _pages)) SetOpen(false);
        };
        _glass.Surface.Radius = Math.Min(16, _glass.Surface.Radius);
        _stage.Children.Add(_glass.Surface);
        _body.Margin = new Thickness(24, 24, 24, 16);
        _body.RenderTransformOrigin = new Point(.5, .5); _body.RenderTransform = _reveal;
        _stage.Children.Add(_body);
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        _body.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        _body.RowDefinitions.Add(new() { Height = GridLength.Auto });

        var searchBar = new Grid { MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Stretch };
        var searchFill = _tint.CloneCurrentValue(); searchFill.Opacity = .28; searchFill.Freeze();
        var input = new Border { Height = 38, Background = searchFill, CornerRadius = new CornerRadius(19), Padding = new Thickness(15, 0, 13, 0) };
        var searchRow = new DockPanel();
        var searchGlyph = new TextBlock { Text = "\uE721", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = _secondaryInk,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        searchRow.Children.Add(searchGlyph);
        var field = new Grid(); StyleField(_search);
        _search.TextChanged += (_, _) => { _hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden; if (_loaded) RefreshFilter(); };
        _hint.Text = T("搜索", "Search"); _hint.Foreground = _secondaryInk; _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(3, 0, 0, 0);
        _hint.IsHitTestVisible = false; AutomationProperties.SetName(_search, T("搜索应用", "Search apps"));
        field.Children.Add(_search); field.Children.Add(_hint); searchRow.Children.Add(field);
        input.Child = searchRow; searchBar.Children.Add(input); _body.Children.Add(searchBar);
        var tabScroll = new ScrollViewer { Content = _tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = double.PositiveInfinity, Margin = new Thickness(0, 12, 0, 12), Focusable = false };
        tabScroll.PreviewMouseWheel += (_, e) => { tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
        var tabRow = new Grid();
        tabRow.ColumnDefinitions.Add(new ColumnDefinition());
        tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabRow.Children.Add(tabScroll);
        _viewButton = ButtonFor("☷", T("切换列表视图", "Toggle list view"), ToggleView);
        _viewButton.Width = 34; _viewButton.Height = 32; _viewButton.Margin = new Thickness(4, 12, 0, 12);
        Grid.SetColumn(_viewButton, 1); tabRow.Children.Add(_viewButton);
        Grid.SetRow(tabRow, 1); _body.Children.Add(tabRow);
        Grid.SetRow(_pages, 2); _body.Children.Add(_pages);
        _message.HorizontalAlignment = HorizontalAlignment.Center; _message.VerticalAlignment = VerticalAlignment.Center;
        _message.TextAlignment = TextAlignment.Center; _message.TextWrapping = TextWrapping.Wrap; _message.Foreground = _ink;
        Grid.SetRow(_message, 2); _body.Children.Add(_message);
        Grid.SetRow(_dots, 3); _body.Children.Add(_dots);
        _dots.Margin = new Thickness(0, 8, 0, 2);
        _stage.Opacity = 0;

        SourceInitialized += (_, _) => Position();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (!_closed) Position(); }, DispatcherPriority.Loaded);
        Loaded += (_, _) =>
        {
            _loaded = true;
            RebuildTabs(); RefreshFilter();
            StartOpen();
        };
        Deactivated += (_, _) => { if (!_preparing) Dispatcher.BeginInvoke(() => { if (!_closed && IsVisible && !_menuVisible && !IsActive && !PointerOnLauncher()) SetOpen(false); }, DispatcherPriority.Normal); };
        Closed += (_, _) => { _closed = true; _outside?.Dispose(); _lifetime.Cancel(); _lifetime.Dispose(); _glass.Dispose(); };
        PreviewKeyDown += KeyPressed;
        InstallPageInput();
    }

    private void Reveal()
    {
        if (!_loaded || _closed || _openingStarted || !IsVisible || _preparing) return;
        _openingStarted = true; SetOpen(true);
    }
    private void StartOpen()
    {
        if (_closed || _preparing || !IsVisible || _interactive) return;
        _interactive = true; _glass.Start();
        if (_glass.HasBackdrop || !_glass.RequiresBackdrop) Reveal();
        _search.Focus(); Keyboard.Focus(_search);
        _outside = new OutsideClickWatcher(Dispatcher, point =>
        {
            if (!_menuVisible && !_closed && !ContainsScreenPoint(this, point) && !((DockWindow)Owner).LaunchpadButtonContains(point)) SetOpen(false);
        });
        LoadCatalog();
    }
    internal void Open() { PrepareForOpen(backdrop: true); Show(); StartOpen(); Activate(); }
    private bool PointerOnLauncher() => NativeMethods.GetForegroundWindow() == new WindowInteropHelper(Owner).Handle && NativeMethods.GetCursorPos(out var point) &&
        ((DockWindow)Owner).LaunchpadButtonContains(new Point(point.X, point.Y));

    private static bool ContainsScreenPoint(Window window, Point p)
    {
        return window.IsVisible && NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle, out var r)
            && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    private void Position()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var area = _screen.WorkingArea;
        double scale = Math.Max(.5, NativeMethods.GetDpiForWindow(new WindowInteropHelper(Owner).Handle) / 96d);
        double w = area.Width / scale, h = area.Height / scale;
        Width = Math.Max(1, Math.Min(w * .50 + 20, w - 20));
        Height = Math.Max(1, Math.Min(h * .60 + 20, h - 20));
        int px = (int)Math.Round(Width * scale), py = (int)Math.Round(Height * scale);
        NativeMethods.SetWindowPos(handle, 0, area.Left + (area.Width - px) / 2, area.Top + (area.Height - py) / 2, px, py, 0x14);
    }

    internal void PrepareForOpen(bool backdrop = false)
    {
        if (IsVisible) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NativeMethods.GetWindowRect(handle, out var before);
        _screen = Forms.Screen.FromHandle(new WindowInteropHelper(Owner).Handle); Position();
        if (NativeMethods.GetWindowRect(handle, out var after) && !before.Equals(after)) _glass.ReleasePreparedBackdrop();
        if (!_prepared)
        {
            _preparing = true; ShowActivated = false; Opacity = 0;
            Show(); UpdateLayout(); Hide();
            Opacity = 1; ShowActivated = true; _preparing = false; _prepared = true;
        }
        if (backdrop) _glass.PrepareBackdrop();
        LoadCatalog();
    }
    internal void ReleasePreparedBackdrop() => _glass.ReleasePreparedBackdrop();

    private async void LoadCatalog()
    {
        if (_closed || _catalogStarted) return;
        _catalogStarted = true;
        var token = _lifetime.Token;
        try
        {
            var apps = await _model.ShellIcons.RunShellAsync(() => LaunchpadCatalog.Read(token));
            if (token.IsCancellationRequested) return;
            _cache(apps); _apps = apps;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            _model.LogDiagnostic("Launchpad · AppsFolder", ex);
            _loadError = T("无法读取已安装的应用", "Unable to read installed apps");
        }
        _reading = false; if (_loaded) RefreshFilter();
    }

    internal void SetOpen(bool open)
    {
        if (_closed || (!open && Dismissing)) return;
        Dismissing = !open;
        if (!_animate) { _stage.Opacity = 1; _reveal.ScaleX = _reveal.ScaleY = 1; if (!open) Close(); return; }
        if (open) Activate();
        double speed = open ? ControlMotion.EntranceSpeed * 1.18 : ControlMotion.ExitSpeed * 1.18;
        ControlMotion.To(_reveal, ScaleTransform.ScaleXProperty, open ? 1 : 1.05, speed: speed);
        ControlMotion.To(_reveal, ScaleTransform.ScaleYProperty, open ? 1 : 1.05, speed: speed);
        ControlMotion.To(_stage, OpacityProperty, open ? 1 : 0, speed: speed, damping: .98,
            completed: () => { if (Dismissing && !_closed) Close(); });
    }

    private void StyleField(TextBox box)
    {
        box.Background = Brushes.Transparent; box.BorderThickness = new Thickness(0); box.Padding = new Thickness(0);
        box.Foreground = _ink; box.CaretBrush = _ink; box.VerticalContentAlignment = VerticalAlignment.Center;
        box.FontSize = 14;
    }

    private ControlTemplate BuildButtonTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border), "chrome");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(Math.Clamp(_palette.CornerRadius, 4, 16)));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        foreach (var state in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty, Button.IsPressedProperty })
        {
            var trigger = new Trigger { Property = state, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, _tint, "chrome")); template.Triggers.Add(trigger);
        }
        return template;
    }

    private Button ButtonFor(object content, string label, Action action, bool selected = false)
    {
        var button = new Button { Content = content, Foreground = _ink, Background = selected ? _tint : Brushes.Transparent,
            Template = _buttonTemplate, FontSize = 13, Cursor = Cursors.Hand, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(1) };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action(); return button;
    }
}
