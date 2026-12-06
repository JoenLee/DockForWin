using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DockForWindows.Views;

internal sealed partial class SettingsWindow
{
    private sealed record SettingsSection(Panel Parent,StackPanel Outer,string Title,string Help);
    private readonly List<SettingsSection> _settingsSections=new();
    private readonly Dictionary<string,ScrollViewer> _settingsPages=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> _controlRoutes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,double> _restoreOffsets=new(StringComparer.Ordinal);
    internal sealed record NavigationState(int Section,SettingsPageHost.NavigationHistory History,Dictionary<string,double> Offsets);
    private static readonly string[] FullKeys=Keys;
    private static readonly string[] FullTitles=LegacyTitles;
    private ScrollViewer _generalPage=null!;
    protected override FrameworkElement BuildGeneralPage()=>_generalPage;
    private void InstallSettingsPages(IReadOnlyList<ScrollViewer> pages,StackPanel preview,FrameworkElement footer,int selected)
    {
        var systemSection=_settingsSections.Single(s=>ReferenceEquals(s.Parent,pages[5].Content));
        var systemRows=(StackPanel)((Border)systemSection.Outer.Children[1]).Child;
        ((TextBlock)systemSection.Outer.Children[0]).Text=LocalizedText.Get("系统与集成");
        foreach(string id in new[]{"animations","hide-taskbar-apps"}){
            var control=pages.SelectMany(WalkSettings).OfType<CheckBox>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
            if(control.Parent is Panel parent){int at=parent.Children.IndexOf(control);parent.Children.Remove(control);if(at>0&&parent.Children[at-1] is Border separator&&separator.Height==1)parent.Children.RemoveAt(at-1);else if(at==0&&parent.Children.Count>0&&parent.Children[0] is Border first&&first.Height==1)parent.Children.RemoveAt(0);}
            AddSettingsRow(systemRows,control);
        }
        var taskbarSection=_settingsSections.Single(s=>ReferenceEquals(s.Parent,pages[7].Content)&&s.Title==LocalizedText.Get("任务栏"));
        taskbarSection.Parent.Children.Remove(taskbarSection.Outer);_settingsSections.Remove(taskbarSection);
        var dockPage=pages[0];var dockBody=(StackPanel)dockPage.Content;
        dockBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);
        if(_live.Parent is Panel liveParent)liveParent.Children.Remove(_live);SetRailPreview(_live);
        var reset=dockBody.Children.OfType<Button>().FirstOrDefault();
        if(reset is not null){dockBody.Children.Remove(reset);_settingsSections.First(s=>ReferenceEquals(s.Parent,dockBody)).Outer.Children.Add(reset);}
        for(int i=1;i<=4;i++){
            var source=(StackPanel)pages[i].Content;
            foreach(var group in _settingsSections.Where(s=>ReferenceEquals(s.Parent,source))){source.Children.Remove(group.Outer);dockBody.Children.Add(group.Outer);}
        }
        var controlPage=pages[7];var controlBody=(StackPanel)controlPage.Content;
        controlBody.Margin=new Thickness(DesignSystem.PageInset,10,DesignSystem.PageInset,28);
        if(_controlLive is { } controlLive){if(controlLive.Parent is Panel controlParent)controlParent.Children.Remove(controlLive);controlLive.Content=LocalizedText.Get("实时预览");controlLive.Margin=new Thickness(0,0,0,16);controlBody.Children.Insert(0,controlLive);}
        for(int i=0;i<pages.Count;i++){
            var source=(StackPanel)pages[i].Content;
            SetSettingsSearch(i,string.Join(" ",_settingsSections.Where(s=>ReferenceEquals(s.Parent,source)).Select(g=>g.Title+" "+g.Help)));
            if(i is 5 or 6){
                _settingsPages.Add(FullKeys[i],pages[i]);
                RegisterSettingsPage(FullKeys[i],11,LocalizedText.Get("通用设置"),false,()=>_generalPage);
            }else RegisterFullPage(FullKeys[i],i==7?7:0,i==7?FullTitles[7]:LocalizedText.Get("程序坞"),false,i==7?controlPage:dockPage);
        }
        _generalPage=(ScrollViewer)base.BuildGeneralPage();_settingsPages.Add("general",_generalPage);
        _settingsPages["system"]=_generalPage;_settingsPages["interface"]=_generalPage;
        foreach(var control in WalkSettings(dockPage)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]="appearance";}
        foreach(var control in WalkSettings(_generalPage)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]="general";}
        _controlRoutes["interface-accent"]="general";
        preview.Margin=new Thickness(DesignSystem.PageInset,4,DesignSystem.PageInset,28);var previewPage=new ScrollViewer{Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        for(int section=0;section<8;section++)RegisterFullPage("settings-preview-"+section,section,LocalizedText.Get("预览"),true,previewPage);
        PageHost.Navigated+=RestoreCurrentScroll;Loaded+=(_,_)=>RestoreCurrentScroll();
        CompleteSettingsShell(footer,selected);
    }
    private void RegisterFullPage(string key,int section,string title,bool detail,ScrollViewer page)
    {
        _settingsPages.Add(key,page);RegisterSettingsPage(key,section,title,detail,()=>page);
        foreach(var control in WalkSettings(page)){string id=AutomationProperties.GetAutomationId(control);if(id.Length>0)_controlRoutes[id]=key;}
    }
    internal IReadOnlyCollection<string> SettingsControlIds=>_controlRoutes.Keys;
    internal bool ShowSetting(string id)
    {
        if(!_controlRoutes.TryGetValue(id,out var route))return false;
        if(route.StartsWith("settings-preview-",StringComparison.Ordinal))route="settings-preview-"+(PageHost.CurrentSection<8?PageHost.CurrentSection:0);
        NavigateSettingsPage(route);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(PageHost.CurrentKey!=route||!_settingsPages.TryGetValue(route,out var page))return;
            var target=WalkSettings(page).OfType<FrameworkElement>().FirstOrDefault(c=>AutomationProperties.GetAutomationId(c)==id);
            if(target is null&&_colors.TryGetValue(id,out var color))target=color;
            target?.BringIntoView();
        });return true;
    }
    internal NavigationState CaptureNavigationState()=>new(PageHost.CurrentSection,PageHost.CaptureHistory(),_settingsPages.ToDictionary(p=>p.Key,p=>p.Value.VerticalOffset,StringComparer.Ordinal));
    internal void RestoreNavigationState(NavigationState? state)
    {
        if(state is null)return;
        foreach(var pair in state.Offsets)_restoreOffsets[pair.Key]=pair.Value;
        PageHost.RestoreHistory(state.History);RestoreCurrentScroll();
    }
    private void RestoreCurrentScroll()
    {
        string key=PageHost.CurrentKey;
        if(!_restoreOffsets.TryGetValue(key,out double offset)||!_settingsPages.TryGetValue(key,out var page))return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(IsLoaded&&PageHost.CurrentKey==key){page.ScrollToVerticalOffset(offset);_restoreOffsets.Remove(key);}});
    }
    private static IEnumerable<DependencyObject> WalkSettings(DependencyObject root)
    {
        var seen=new HashSet<DependencyObject>();var stack=new Stack<DependencyObject>();stack.Push(root);
        while(stack.Count>0){var item=stack.Pop();if(!seen.Add(item))continue;yield return item;foreach(var child in LogicalTreeHelper.GetChildren(item))if(child is DependencyObject logical)stack.Push(logical);if(item is Visual)for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)stack.Push(VisualTreeHelper.GetChild(item,i));}
    }
    private Button SettingsButton(string title,RoutedEventHandler action,bool primary=false)
    {var button=new Button{Content=title,Margin=new Thickness(8,0,0,0),MinWidth=72};button.Click+=action;if(primary)button.Style=(Style)FindResource("SettingsPrimaryButton");return button;}
}
