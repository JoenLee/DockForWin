using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    internal const double TabBarHeight=52;
    private static readonly (string Title,string Key)[] Tabs={("程序坞","appearance"),("控制中心","control-center"),("通用","general")};
    private readonly List<(Button Button,TextBlock Text)> _tabs=new();
    private Grid? _categoryHost;
    private readonly System.Windows.Shapes.Ellipse _categorySelection=new(){Width=52,Height=52,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false,Visibility=Visibility.Hidden,RenderTransform=new TranslateTransform(),Stretch=Stretch.Uniform,Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=6,ShadowDepth=1,Direction=270,Opacity=.18}};
    private int _selectedTab;
    private bool _permanentClose;
    private WindowState _restoreState=WindowState.Normal;
    private readonly StackPanel _toolbarActions=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};

    private readonly ContextMenu _railMenu=new();
    private Button? _railSaveButton;
    private TextBlock? _railSaveLabel;
    protected void SetToolbarActions(Button cancel,Button save)
    {
        _toolbarActions.Children.Clear();_railSaveButton=save;save.Content=SaveGlyph();
        RailButton(save);save.ContextMenu=_railMenu;save.ToolTip=LocalizedText.Get("保存设置");
        var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};stack.Children.Add(save);
        _railSaveLabel=new TextBlock{Text=LocalizedText.Get("保存设置"),FontSize=8.5,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,3,0,0),MaxWidth=64,TextWrapping=TextWrapping.Wrap};
        stack.Children.Add(_railSaveLabel);_toolbarActions.Children.Add(stack);
        var discard=new MenuItem{Header=LocalizedText.Get("取消")};AutomationProperties.SetAutomationId(discard,"settings-discard-draft");
        discard.Click+=(_,_)=>cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));_railMenu.Items.Add(discard);
    }
    private static FrameworkElement SaveGlyph(bool saved=false)
    {
        var glyph=new System.Windows.Shapes.Path{Data=Geometry.Parse("M2,6 L5,9 L11,2"),Stroke=saved?Brushes.White:Brushes.Black,StrokeThickness=2,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=15,Height=13,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        if(!saved)glyph.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor,typeof(Button),1)});return glyph;
    }
    protected void SetRailSaveFeedback(bool saved)
    {
        if(_railSaveButton is null)return;
        _railSaveButton.Content=SaveGlyph(saved);if(saved)_railSaveButton.Background=DesignSystem.Brush(DesignSystem.Hex(Design.Dark?"#16794F":"#00865B"));else _railSaveButton.SetResourceReference(Control.BackgroundProperty,"SettingsRailButton");
        if(_railSaveLabel is not null)_railSaveLabel.Text=LocalizedText.Get(saved?"设置已保存":"保存设置");
    }
    protected void SetRailPreview(CheckBox preview)
    {
        preview.Visibility=Visibility.Collapsed;preview.Margin=new Thickness(0);
        var item=new MenuItem{Header=preview.Content,IsCheckable=true};AutomationProperties.SetAutomationId(item,"settings-preview-menu");
        item.SetBinding(MenuItem.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){Source=preview,Mode=System.Windows.Data.BindingMode.TwoWay});_railMenu.Items.Add(item);
    }
    private void RailButton(Button button)
    {
        ApplyGlassControl(button);button.SetResourceReference(Control.ForegroundProperty,"SettingsInk");button.MinWidth=0;button.Width=button.Height=button.MinHeight=36;button.Margin=new Thickness(0);button.Padding=new Thickness(0);
        WindowChrome.SetIsHitTestVisibleInChrome(button,true);
    }
    private GlassButtonChrome RailGlass(string id)
    {
        var chrome=new GlassButtonChrome{HighlightsEnabled=false,Radius=100,Elevation=1.6,SideDarkness=.06,EdgeThickness=new Thickness(.7)};
        chrome.SetResourceReference(GlassButtonChrome.SurfaceBrushProperty,"SettingsRailGlass");chrome.SetResourceReference(GlassButtonChrome.EdgeBrushProperty,"SettingsRailEdge");
        AutomationProperties.SetAutomationId(chrome,id);return chrome;
    }
    private static int TabFor(int section)=>section switch{>=0 and <=4=>0,7=>1,_=>2};

    private FrameworkElement BuildTabBar()
    {
        var bar=new Grid();bar.SetResourceReference(Panel.BackgroundProperty,"SettingsCanvas");
        var title=new TextBlock{Text="DockForWin",FontFamily=DesignSystem.DisplayFont,FontSize=14,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(title,"settings-app-title");bar.Children.Add(title);
        var controls=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,24,0)};
        controls.Children.Add(Traffic(LocalizedText.Get("最小化"),"minimize","−","#F7D789","#93600C",HideToTray));
        controls.Children.Add(Traffic(LocalizedText.Get("最大化或还原"),"maximize","+","#9CD591","#276C28",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized));
        controls.Children.Add(Traffic(LocalizedText.Get("关闭"),"close","×","#F6A099","#A32E29",HideToTray));bar.Children.Add(controls);
        Closing+=(_,e)=>{if(!_permanentClose){e.Cancel=true;HideToTray();}};
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)HideToTray();else _restoreState=WindowState;};return bar;
    }
    private Grid BuildSidebar()
    {
        var sidebar=new Grid();AutomationProperties.SetAutomationId(sidebar,"settings-compact-rail");
        sidebar.RowDefinitions.Add(new(){Height=new GridLength(130)});sidebar.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});sidebar.RowDefinitions.Add(new(){Height=new GridLength(112)});
        var history=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,8)};
        _back=Arrow(LocalizedText.Get("返回"),true,()=>_pages.Back());_forward=Arrow(LocalizedText.Get("前进"),false,()=>_pages.Forward());
        foreach(var button in new[]{_back,_forward}){RailButton(button);button.Margin=new Thickness(0,0,0,14);history.Children.Add(button);}sidebar.Children.Add(history);
        var rows=new StackPanel{Margin=new Thickness(6)};
        _categoryHost=new Grid{ClipToBounds=false};_categorySelection.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"SettingsNavSelection");AutomationProperties.SetAutomationId(_categorySelection,"settings-navigation-selection");_categoryHost.Children.Add(_categorySelection);_categoryHost.Children.Add(rows);
        _categoryHost.Loaded+=(_,_)=>MoveCategorySelection(false);_categoryHost.SizeChanged+=(_,_)=>MoveCategorySelection(false);_categoryHost.Unloaded+=(_,_)=>{var shift=(TranslateTransform)_categorySelection.RenderTransform;SettingsSwitchMotion.Move(shift,TranslateTransform.YProperty,shift.Y,0);_categorySelection.Visibility=Visibility.Hidden;};
        var card=RailGlass("settings-category-glass");card.SetResourceReference(GlassButtonChrome.SurfaceBrushProperty,"SettingsNavPanel");card.Width=64;card.VerticalAlignment=VerticalAlignment.Center;card.HorizontalAlignment=HorizontalAlignment.Center;card.Children.Add(_categoryHost);Grid.SetRow(card,0);Grid.SetRowSpan(card,3);sidebar.Children.Add(card);
        string[] glyphs={"Desktop","Options","Settings","Sparkles"};
        for(int i=0;i<Tabs.Length;i++){
            int index=i;var row=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            var icon=new ControlCenterIcon(glyphs[i]){Width=19,Height=19,HorizontalAlignment=HorizontalAlignment.Center};icon.SetResourceReference(ControlCenterIcon.BrushProperty,"SettingsNavInk");row.Children.Add(icon);
            var text=new TextBlock{Text=LocalizedText.Get(Tabs[i].Title),Visibility=Visibility.Collapsed,FontSize=9.5,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,0),LineHeight=11};
            text.SetResourceReference(TextBlock.ForegroundProperty,"SettingsNavInk");row.Width=48;row.Children.Add(text);
            var button=new Button{Content=row,Width=52,Height=52,Padding=new Thickness(1,3,1,3),Margin=new Thickness(0,i==0?0:10,0,0),Template=CircleSidebarTemplate(),ToolTip=LocalizedText.Get(Tabs[i].Title),HorizontalContentAlignment=HorizontalAlignment.Center};
            AutomationProperties.SetAutomationId(button,"settings-tab-"+Tabs[i].Key);AutomationProperties.SetName(button,LocalizedText.Get(Tabs[i].Title));
            button.Click+=(_,_)=>NavigateTab(index);rows.Children.Add(button);_tabs.Add((button,text));
        }
        var actions=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,36)};
        _toolbarActions.Orientation=Orientation.Vertical;_toolbarActions.Margin=new Thickness(0);actions.Children.Add(_toolbarActions);
        Grid.SetRow(actions,2);sidebar.Children.Add(actions);return sidebar;
    }
    private static ControlTemplate CircleSidebarTemplate()
    {
        var root=new FrameworkElementFactory(typeof(Grid));root.SetValue(Panel.BackgroundProperty,Brushes.Transparent);
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);root.AppendChild(content);
        return new ControlTemplate(typeof(Button)){VisualTree=root};
    }
    protected static ControlTemplate SidebarTemplate(double? radius=null,double exponent=2.5)
    {
        var border=new FrameworkElementFactory(radius.HasValue?typeof(SquircleBorder):typeof(Border)){Name="Selection"};border.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius??Math.Max(0,SidebarRadius-6)));if(radius.HasValue)border.SetValue(SquircleBorder.ExponentProperty,exponent);
        border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        border.SetBinding(Border.PaddingProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);presenter.SetBinding(FrameworkElement.HorizontalAlignmentProperty,new System.Windows.Data.Binding("HorizontalContentAlignment"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});border.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        if(radius.HasValue){var selected=new Trigger{Property=FrameworkElement.TagProperty,Value=true};selected.Setters.Add(new Setter(UIElement.EffectProperty,new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=6,ShadowDepth=1,Direction=270,Opacity=.18},"Selection"));template.Triggers.Add(selected);}return template;
    }
    private Button Traffic(string name,string id,string glyph,string fill,string edge,Action action)
    {
        var button=new Button{Style=(Style)FindResource("SettingsTrafficButton"),Background=DesignSystem.Brush(DesignSystem.Hex(fill)),BorderBrush=DesignSystem.Brush(DesignSystem.Hex(edge)),Content=new WindowControlGlyph(glyph,DesignSystem.Brush(DesignSystem.Hex(edge)),DesignSystem.Brush(DesignSystem.Hex(fill))),ToolTip=name,Margin=new Thickness(2,0,2,0)};
        AutomationProperties.SetAutomationId(button,"settings-shell-window-"+id);AutomationProperties.SetName(button,name);WindowChrome.SetIsHitTestVisibleInChrome(button,true);var scale=new ScaleTransform(1,1);button.RenderTransform=scale;button.RenderTransformOrigin=new Point(.5,.5);
        void Hover(double target){double seconds=_draft.Animations&&SystemParameters.ClientAreaAnimation ? .12 : 0;foreach(var property in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})scale.BeginAnimation(property,new System.Windows.Media.Animation.DoubleAnimation(target,TimeSpan.FromSeconds(seconds)){EasingFunction=new System.Windows.Media.Animation.CubicEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseOut}});}
        button.MouseEnter+=(_,_)=>Hover(1.12);button.MouseLeave+=(_,_)=>Hover(1);button.Click+=(_,_)=>action();return button;
    }
    internal void HideToTray(){if(WindowState!=WindowState.Minimized)_restoreState=WindowState;Hide();}
    internal void RestoreFromTray(){var state=_restoreState;WindowState=state;Show();DockForWindows.Services.NativeMethods.ShowWindowAsync(new System.Windows.Interop.WindowInteropHelper(this).Handle,state==WindowState.Maximized?3:9);Activate();Focus();}
    internal void ClosePermanently(){_permanentClose=true;Close();}
    private void NavigateTab(int index){if(_pages.CurrentKey!=Tabs[index].Key)_pages.Navigate(Tabs[index].Key);}
    private void SelectTab(int index,bool animate)
    {
        _selectedTab=index;
        for(int i=0;i<_tabs.Count;i++){
            var (button,text)=_tabs[i];bool selected=i==index;button.Tag=selected;
            button.SetResourceReference(Control.BackgroundProperty,selected?"SettingsNavSelection":"SettingsNavChip");
            text.SetResourceReference(TextBlock.ForegroundProperty,"SettingsNavInk");text.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
        }
        MoveCategorySelection(animate);
    }
    private void MoveCategorySelection(bool animate)
    {
        if(_categoryHost is null||!_categoryHost.IsLoaded||_selectedTab<0||_selectedTab>=_tabs.Count)return;
        var button=_tabs[_selectedTab].Button;if(button.ActualWidth<=0||button.ActualHeight<=0)return;
        double diameter=Math.Min(button.ActualWidth,button.ActualHeight);var origin=button.TranslatePoint(new Point((button.ActualWidth-diameter)/2,(button.ActualHeight-diameter)/2),_categoryHost);
        _categorySelection.Width=_categorySelection.Height=diameter;var shift=(TranslateTransform)_categorySelection.RenderTransform;shift.X=origin.X;
        bool motion=animate&&_categorySelection.Visibility==Visibility.Visible&&_draft.Animations&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
        SettingsSwitchMotion.Move(shift,TranslateTransform.YProperty,origin.Y,motion?.2:0);_categorySelection.Visibility=Visibility.Visible;
    }
    private void UpdateTabLine(bool animate){_pages.OpacityMask=null;}
}
