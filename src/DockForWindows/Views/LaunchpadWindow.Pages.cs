using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Diagnostics;
using System.Text;
using System.Threading;
using DockForWindows.Models;
using DockForWindows.Services;

namespace DockForWindows.Views;

internal sealed partial class LaunchpadWindow
{
    private readonly Dictionary<int, UniformGrid> _visiblePages = new();
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private List<LaunchpadApp> _filtered = new();
    private int _page, _cols = 6, _rows = 4;
    private int PerPage => _cols * _rows;
    private int PageCount => Math.Max(1, (_filtered.Count + PerPage - 1) / PerPage);
    private Point? _down;
    private bool _drag;
    private double _pageShown, _pageSpeed, _dragFrom, _dragSpeed, _lastDragX;
    private long _pageTick, _dragTick;
    private bool _pageMoving;
    private int _wheel;
    private bool _listMode;
    private readonly ScrollViewer _listScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed };
    private readonly StackPanel _listRows = new();
    private readonly TranslateTransform _listOverscroll = new();
    private readonly ListScrollMotion _listMotion;
    private CancellationTokenSource? _listIcons;

    private void ScrollList(int delta) => _listMotion.Scroll(delta);
    private void StopListMotion() => _listMotion.Stop();

    private void ToggleView()
    {
        StopListMotion();
        _listMode = !_listMode;
        _viewButton.Content = _listMode ? "▦" : "☷";
        _viewButton.ToolTip = _listMode ? T("切换网格视图", "Grid view") : T("切换列表视图", "List view");
        RefreshFilter();
    }

    private void CancelListIcons()
    {
        _listIcons?.Cancel(); _listIcons?.Dispose(); _listIcons = null;
    }
    private void RefreshList()
    {
        StopListMotion(); CancelListIcons(); _listIcons = new CancellationTokenSource(); var cancellation = _listIcons.Token;
        _listRows.Children.Clear();
        const int columns = 8;
        if (_category == "all" && _search.Text.Length == 0)
        {
            var pinned = _model.Items.Where(item => item.IsPinned).Select(item =>
                _filtered.FirstOrDefault(app => string.Equals(app.Pin.Name, item.Name, StringComparison.OrdinalIgnoreCase)))
                .OfType<LaunchpadApp>().DistinctBy(app => app.Pin.Target).Take(columns).ToList();
            if (pinned.Count > 0) AddListSection(T("最常用", "Frequently used"), pinned, columns, cancellation);
        }
        foreach (var group in _filtered.OrderBy(app => app.Pin.Name, StringComparer.CurrentCultureIgnoreCase)
            .GroupBy(app => Initial(app.Pin.Name)).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            AddListSection(group.Key, group, columns, cancellation);
        _listScroll.ScrollToTop();
    }

    private static readonly (int Code, char Letter)[] PinyinBoundaries =
    {
        (-20319,'A'),(-20284,'B'),(-19776,'C'),(-19219,'D'),(-18711,'E'),(-18527,'F'),(-18240,'G'),
        (-17923,'H'),(-17418,'J'),(-16475,'K'),(-16213,'L'),(-15641,'M'),(-15166,'N'),(-14923,'O'),
        (-14915,'P'),(-14631,'Q'),(-14150,'R'),(-14091,'S'),(-13319,'T'),(-12839,'W'),(-12557,'X'),
        (-11848,'Y'),(-11056,'Z')
    };
    private static readonly Encoding PinyinEncoding = CreatePinyinEncoding();
    private static Encoding CreatePinyinEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }
    internal static string Initial(string name)
    {
        if (name.Length == 0) return "#";
        char first = char.ToUpperInvariant(name[0]);
        if (first is >= 'A' and <= 'Z') return first.ToString();
        var bytes = PinyinEncoding.GetBytes(new[] { first });
        if (bytes.Length != 2) return "#";
        int code = bytes[0] * 256 + bytes[1] - 65536;
        for (int i = PinyinBoundaries.Length - 1; i >= 0; i--)
            if (code >= PinyinBoundaries[i].Code) return PinyinBoundaries[i].Letter.ToString();
        return "#";
    }

    private void AddListSection(string heading, IEnumerable<LaunchpadApp> apps, int columns, CancellationToken cancellation)
    {
        _listRows.Children.Add(new TextBlock { Text = heading, Foreground = _ink, FontWeight = FontWeights.SemiBold,
            FontSize = 13, Margin = new Thickness(16, 12, 0, 8) });
        var grid = new UniformGrid { Columns = columns };
        foreach (var app in apps)
        {
            var tile = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var icon = new Image { Width = 48, Height = 48, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            var title = new TextBlock { Text = app.Pin.Name, Foreground = _ink, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, MaxWidth = 84, Margin = new Thickness(0, 5, 0, 0) };
            tile.Children.Add(icon); tile.Children.Add(title);
            var button = ButtonFor(tile, app.Pin.Name, () => Launch(app));
            button.Height = 88; button.Padding = new Thickness(2); button.ToolTip = app.Pin.Name;
            grid.Children.Add(button);
            LoadListIcon(icon, app.Pin, cancellation);
        }
        _listRows.Children.Add(grid);
    }

    private async void LoadListIcon(Image image, PinnedItem pin, CancellationToken cancellation)
    {
        if (_iconCache.TryGetValue(pin.Target, out var cached)) { image.Source = cached; return; }
        try
        {
            var icon = await _model.ShellIcons.GetAsync(pin, cancellation: cancellation);
            if (!_closed && !cancellation.IsCancellationRequested) image.Source = _iconCache[pin.Target] = IconPresentation.Normalize(icon, pin.Kind, _palette.Dark);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { _model.LogDiagnostic("Launchpad list icon: " + pin.Name, ex); }
    }

    private void RebuildTabs()
    {
        _tabs.Children.Clear();
        if (_picking is not null)
        {
            StyleField(_groupName); _groupName.Width = 138; _groupName.MaxLength = 64; _groupName.Margin = new Thickness(8, 0, 10, 0);
            _groupName.ToolTip = T("分类名称", "Category name");
            _tabs.Children.Add(_groupName);
            AddTab(T("保存", "Save"), SaveGroup);
            AddTab(T("取消", "Cancel"), () => EndPick(_group));
            return;
        }
        void Select(string key, LaunchpadGroup? group)
        {
            _category = key; _group = group; _search.Clear(); RebuildTabs(); RefreshFilter(); _search.Focus();
        }
        AddTab(T("所有", "All"), () => Select("all", null), _category == "all");
        foreach (var preset in LaunchpadCatalog.Categories)
            AddTab(T(preset.Chinese, preset.English), () => Select(preset.Key, null), _category == preset.Key);
        foreach (var group in _model.Settings.LaunchpadGroups)
        {
            var tab = AddTab(group.Name, () => Select("custom", group), _group == group);
            var menu = new ContextMenu();
            var edit = new MenuItem { Header = T("编辑分类", "Edit category") };
            edit.Click += (_, _) => StartPick(group);
            menu.Items.Add(edit); DockMenuStyle.Apply(menu);
            menu.Opened += (_, _) => _menuVisible = true;
            menu.Closed += (_, _) => _menuVisible = false;
            tab.ContextMenu = menu;
        }
        var add = ButtonFor("+", T("添加分类", "Add category"), () => StartPick(null)); add.ToolTip = T("添加分类", "Add category"); _tabs.Children.Add(add);
    }

    private Button AddTab(string label, Action action, bool selected = false)
    {
        var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 108 };
        var button = ButtonFor(text, label, action, selected); button.ToolTip = label;
        _tabs.Children.Add(button); return button;
    }

    private void StartPick(LaunchpadGroup? group)
    {
        _group = group;
        _picking = new HashSet<string>(group?.Targets ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        _groupName.Text = group?.Name ?? T("新分类", "New category"); _search.Clear();
        RebuildTabs(); RefreshFilter(); _groupName.Focus(); _groupName.SelectAll();
    }

    private void EndPick(LaunchpadGroup? group)
    {
        _picking = null; _group = group; _category = group is null ? "all" : "custom";
        _search.Clear(); RebuildTabs(); RefreshFilter(); _search.Focus();
    }

    private void SaveGroup()
    {
        if (_picking is null) return;
        string name = _groupName.Text.Trim();
        if (name.Length == 0 || _model.Settings.LaunchpadGroups.Any(g => g != _group && string.Equals(name, g.Name, StringComparison.OrdinalIgnoreCase)))
        {
            _groupName.Focus(); _groupName.SelectAll();
            _message.Text = T("请输入未使用的分类名称", "Enter a unique category name"); _message.Visibility = Visibility.Visible;
            return;
        }
        var saved = new LaunchpadGroup { Name = name, Targets = _picking.ToList() };
        var groups = _model.Settings.LaunchpadGroups.ToList();
        if (_group is null) groups.Add(saved); else groups[groups.IndexOf(_group)] = saved;
        if (_model.TrySaveLaunchpadGroups(groups))
            EndPick(_model.Settings.LaunchpadGroups.First(g => g.Name == name));
    }

    private void RefreshFilter()
    {
        string query = _search.Text.Trim();
        var selected = _group?.Targets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _filtered = _apps.Where(app => (_picking is not null || query.Length != 0 || _category == "all" ||
            (_category == "custom" ? selected?.Contains(app.Pin.Target) == true : _category == app.Category))
            && (query.Length == 0 || LaunchpadCatalog.Matches(app, query))).ToList();
        _message.Text = _loadError ?? (_reading ? T("正在读取应用…", "Loading apps…") :
            query.Length > 0 ? T("没有匹配的应用", "No matching apps") : T("此分类中没有应用", "No apps in this category"));
        _message.Visibility = _filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_listMode) RefreshList();
        ResetPages();
    }

    private void ResetPages()
    {
        StopPageMotion();
        _pages.Visibility = _listMode ? Visibility.Collapsed : Visibility.Visible;
        _listScroll.Visibility = _listMode ? Visibility.Visible : Visibility.Collapsed;
        _visiblePages.Clear(); _pages.Children.Clear(); _page = 0; _pageShown = _pageSpeed = 0;
        if (!_listMode) { CancelListIcons(); _listRows.Children.Clear(); Snap(0, false); } else _dots.Children.Clear();
    }

    private UniformGrid Page(int index)
    {
        if (_visiblePages.TryGetValue(index, out var known)) return known;
        var page = new UniformGrid { Columns = _cols, Rows = _rows, ClipToBounds = true,
            RenderTransform = new TranslateTransform((index - _pageShown) * _pages.ActualWidth, 0) };
        _visiblePages[index] = page; _pages.Children.Add(page);
        var images = new List<(Image Image, PinnedItem Pin)>();
        double iconSize = Math.Clamp(Math.Min(_pages.ActualHeight / _rows - 28, _pages.ActualWidth / _cols - 16), 16, _cols >= 6 ? 56 : 48);
        foreach (var app in _filtered.Skip(index * PerPage).Take(PerPage))
        {
            var tile = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var image = new Image { Width = iconSize, Height = iconSize, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            var title = new TextBlock { Text = app.Pin.Name, Foreground = _ink, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, MaxWidth = Math.Max(20, _pages.ActualWidth / _cols - 16), FontSize = 13, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 0) };
            tile.Children.Add(image); tile.Children.Add(title);
            Button? button = null;
            button = ButtonFor(tile, app.Pin.Name, () =>
            {
                if (_picking is null) { Launch(app); return; }
                if (!_picking.Add(app.Pin.Target)) _picking.Remove(app.Pin.Target);
                button!.Background = _picking.Contains(app.Pin.Target) ? _tint : Brushes.Transparent;
            }, _picking?.Contains(app.Pin.Target) == true);
            button.Padding = new Thickness(2); button.ToolTip = app.Pin.Name;
            page.Children.Add(button); images.Add((image, app.Pin));
        }
        LoadIcons(page, images);
        return page;
    }

    private async void LoadIcons(UniformGrid page, List<(Image Image, PinnedItem Pin)> images)
    {
        if (_closed) return;
        var cancellation = _lifetime.Token;
        foreach (var (image, pin) in images)
        {
            if (_closed || !_pages.Children.Contains(page)) return;
            if (_iconCache.TryGetValue(pin.Target, out var cached)) { image.Source = cached; continue; }
            try
            {
                var icon = await _model.ShellIcons.GetAsync(pin, cancellation: cancellation);
                if (!_closed && _pages.Children.Contains(page))
                    image.Source = _iconCache[pin.Target] = IconPresentation.Normalize(icon, pin.Kind, _palette.Dark);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
            catch (ObjectDisposedException) { return; }
            catch (Exception ex) { _model.LogDiagnostic("Launchpad icon: " + pin.Name, ex); }
        }
    }

    private void Launch(LaunchpadApp app)
    {
        try { _launcher.Launch(app.Pin); SetOpen(false); }
        catch (Exception ex) { _model.LogDiagnostic("Launchpad: " + app.Pin.Name, ex); _message.Text = ex.Message; _message.Visibility = Visibility.Visible; }
    }

    private void KeepPages(int current, int neighbor)
    {
        foreach (var (index, page) in _visiblePages)
        {
            if (index == current || index == neighbor) continue;
            ControlMotion.Stop(page.RenderTransform, TranslateTransform.XProperty, ((TranslateTransform)page.RenderTransform).X);
            _visiblePages.Remove(index);
            _pages.Children.Remove(page);
        }
    }

    private static void StepPage(ref double position, ref double velocity, double target, double seconds, double damping)
    {
        // Ported from Atrium's motion::Spring.Step; MIT notice: docs/third-party/ATRIUM-LICENSE.txt.
        double omega = 2 * Math.PI / (.42 / 1.18), offset = position - target, before = velocity;
        if (Math.Abs(damping - 1) < .001)
        {
            double b = before + omega * offset, decay = Math.Exp(-omega * seconds);
            position = target + decay * (offset + b * seconds);
            velocity = decay * (before - omega * seconds * b);
        }
        else
        {
            double a = damping * omega, frequency = omega * Math.Sqrt(1 - damping * damping);
            double decay = Math.Exp(-a * seconds), cosine = Math.Cos(frequency * seconds), sine = Math.Sin(frequency * seconds);
            position = target + decay * (offset * cosine + (before + a * offset) / frequency * sine);
            velocity = decay * (before * cosine - (a * before + omega * omega * offset) / frequency * sine);
        }
    }

    private void StartPageMotion()
    {
        if (_pageMoving || !_animate || _listMode) return;
        _pageMoving = true; _pageTick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += MovePage;
    }

    private void StopPageMotion()
    {
        if (!_pageMoving) return;
        CompositionTarget.Rendering -= MovePage; _pageMoving = false;
    }

    private void MovePage(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Clamp((now - _pageTick) / (double)Stopwatch.Frequency, 0, .05); _pageTick = now;
        bool edge = _pageShown < 0 || _pageShown > PageCount - 1;
        StepPage(ref _pageShown, ref _pageSpeed, _page, dt, edge ? .9 : 1);
        if (Math.Abs(_pageShown - _page) < .002 && Math.Abs(_pageSpeed) < .01)
        { _pageShown = _page; _pageSpeed = 0; StopPageMotion(); }
        UpdateVisiblePages();
    }

    private void UpdateVisiblePages()
    {
        if (_listMode || _pages.ActualWidth < 1) return;
        int left = (int)Math.Floor(_pageShown);
        if (Math.Abs(_pageShown - Math.Round(_pageShown)) < .00001 && _page < _pageShown) left--;
        int right = left + 1;
        KeepPages(left, right);
        for (int index = left; index <= right; index++)
            if (index >= 0 && index < PageCount)
                ((TranslateTransform)Page(index).RenderTransform).X = (index - _pageShown) * _pages.ActualWidth;
    }

    private void Snap(int destination, bool animate = true)
    {
        _page = Math.Clamp(destination, 0, PageCount - 1);
        if (!animate || !_animate) { StopPageMotion(); _pageShown = _page; _pageSpeed = 0; UpdateVisiblePages(); }
        else { UpdateVisiblePages(); StartPageMotion(); }
        _dots.Children.Clear();
        if (PageCount < 2) return;
        for (int i = 0; i < PageCount; i++)
        {
            if (PageCount > 12 && i != 0 && i != PageCount - 1 && Math.Abs(i - _page) > 4) continue;
            int p = i;
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = _ink, Opacity = i == _page ? 1 : .35 };
            var button = ButtonFor(dot, T("第 ", "Page ") + (i + 1), () => Snap(p));
            button.Padding = new Thickness(5); _dots.Children.Add(button);
        }
    }

    private void InstallPageInput()
    {
        _listScroll.Content = _listRows;
        _listRows.RenderTransform = _listOverscroll;
        Closed += (_, _) => { CancelListIcons(); StopListMotion(); StopPageMotion(); };
        Grid.SetRow(_listScroll, 2); _body.Children.Add(_listScroll);
        _pages.SizeChanged += (_, _) =>
        {
            if (!_loaded || _pages.ActualWidth < 1 || _pages.ActualHeight < 1) return;
            int cols = Math.Clamp((int)(_pages.ActualWidth / 110), 1, 6);
            int rows = Math.Clamp((int)(_pages.ActualHeight / 72), 1, 4);
            if (_cols != cols || _rows != rows || _visiblePages.Count != 0)
            { _cols = cols; _rows = rows; ResetPages(); }
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (e.Delta != 0 && !_tabs.IsMouseOver) { if (_listMode) ScrollList(e.Delta); else Wheel(-e.Delta); e.Handled = true; }
        };
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
        {
            if (!_listMode && msg == 0x020E && !_tabs.IsMouseOver) { Wheel((short)((long)w >> 16)); handled = true; } return 0;
        });
        _pages.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _down = e.GetPosition(_pages); _drag = false; _dragFrom = _pageShown;
            _lastDragX = _down.Value.X; _dragSpeed = 0; _dragTick = Stopwatch.GetTimestamp();
        };
        _pages.PreviewMouseMove += (_, e) =>
        {
            if (_down is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            double delta = e.GetPosition(_pages).X - start.X;
            if (!_drag && Math.Abs(delta) < SystemParameters.MinimumHorizontalDragDistance * 2) return;
            if (!_drag) { _drag = true; StopPageMotion(); _pages.CaptureMouse(); }
            double raw = _dragFrom - delta / Math.Max(1, _pages.ActualWidth);
            double held = Math.Clamp(raw, 0, PageCount - 1);
            _pageShown = held + Math.Clamp((raw - held) * .2, -.45, .45);
            long now = Stopwatch.GetTimestamp();
            double dt = (now - _dragTick) / (double)Stopwatch.Frequency;
            if (dt > 0) _dragSpeed = _dragSpeed * .6 + ((e.GetPosition(_pages).X - _lastDragX) / Math.Max(1, _pages.ActualWidth) / dt) * .4;
            _dragTick = now; _lastDragX = e.GetPosition(_pages).X;
            UpdateVisiblePages();
            e.Handled = true;
        };
        _pages.PreviewMouseLeftButtonUp += (_, e) =>
        {
            _down = null; if (!_drag) return; _drag = false;
            double moved = _pageShown - _dragFrom;
            int next = Math.Abs(moved) > .2 ? (int)Math.Round(_pageShown, MidpointRounding.AwayFromZero) : _page;
            if (next == _page && Math.Abs(_dragSpeed) > .55) next = _page - Math.Sign(_dragSpeed);
            _pages.ReleaseMouseCapture(); _pageSpeed = -_dragSpeed; Snap(next); e.Handled = true;
        };
        _pages.LostMouseCapture += (_, _) => { if (_drag && !_pages.IsMouseCaptured) { _drag = false; _down = null; _pageSpeed = 0; Snap(_page); } };
    }

    private void Wheel(int delta)
    {
        if (Math.Sign(delta) != Math.Sign(_wheel)) _wheel = 0;
        _wheel += delta; if (Math.Abs(_wheel) < 120) return;
        int next = _page + Math.Sign(_wheel);
        if (next < 0 || next >= PageCount)
        {
            _pageShown += Math.Sign(_wheel) * .08;
            Snap(_page);
        }
        else Snap(next);
        _wheel = 0;
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        { if (_picking is not null) EndPick(_group); else SetOpen(false); e.Handled = true; return; }
        if (e.Key == Key.Enter && _picking is null && _search.IsKeyboardFocused && _filtered.Count > 0)
        { Launch(_filtered[_page * PerPage]); e.Handled = true; return; }
        if (e.Key is Key.PageDown or Key.PageUp || (e.Key is Key.Right or Key.Left && !_groupName.IsKeyboardFocused && (!_search.IsKeyboardFocused || _search.Text.Length == 0)))
        { Snap(_page + (e.Key is Key.PageDown or Key.Right ? 1 : -1)); e.Handled = true; }
    }
}
