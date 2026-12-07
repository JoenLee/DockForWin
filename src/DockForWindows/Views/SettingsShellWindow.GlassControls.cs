using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace DockForWindows.Views;

internal partial class SettingsShellWindow
{
    protected void ApplyGlassControl(Button button)
    {
        var chrome=new FrameworkElementFactory(typeof(GlassButtonChrome));
        chrome.SetValue(GlassButtonChrome.SideDarknessProperty,.06);
        chrome.Name="Chrome";chrome.SetValue(GlassButtonChrome.HighlightsEnabledProperty,false);chrome.SetValue(GlassButtonChrome.RadiusProperty,100d);chrome.SetValue(GlassButtonChrome.ElevationProperty,1.8);
        chrome.SetBinding(GlassButtonChrome.SurfaceBrushProperty,new Binding("Background"){RelativeSource=RelativeSource.TemplatedParent});
        chrome.SetValue(GlassButtonChrome.EdgeBrushProperty,new SolidColorBrush(Color.FromArgb(65,255,255,255)));
        chrome.SetValue(GlassButtonChrome.EdgeThicknessProperty,new Thickness(.6));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter)){Name="Glyph"};
        presenter.SetBinding(ContentPresenter.ContentProperty,new Binding("Content"){RelativeSource=RelativeSource.TemplatedParent});
        presenter.SetBinding(ContentPresenter.ContentTemplateProperty,new Binding("ContentTemplate"){RelativeSource=RelativeSource.TemplatedParent});
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        presenter.SetBinding(FrameworkElement.MarginProperty,new Binding("Padding"){RelativeSource=RelativeSource.TemplatedParent});chrome.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)){VisualTree=chrome};
        var hover=new Trigger{Property=IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(GlassButtonChrome.ElevationProperty,2.6,"Chrome"));hover.Setters.Add(new Setter(GlassButtonChrome.InteractionProperty,.16,"Chrome"));template.Triggers.Add(hover);
        var disabled=new Trigger{Property=IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(OpacityProperty,.35,"Glyph"));template.Triggers.Add(disabled);
        button.Template=template;button.SetResourceReference(Control.BackgroundProperty,"SettingsRailButton");button.Height=30;button.MinHeight=30;
        AttachGlassHover(button);
    }
    private void AttachGlassHover(FrameworkElement control)
    {
        var scale=new ScaleTransform(1,1);control.RenderTransform=scale;control.RenderTransformOrigin=new Point(.5,.5);
        void Move(double target){foreach(var property in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty}){
            if(_draft.Animations&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast)ControlMotion.To(scale,property,target,speed:2.4);
            else ControlMotion.Stop(scale,property,target);
        }}
        control.MouseEnter+=(_,_)=>Move(1.12);control.MouseLeave+=(_,_)=>Move(1);control.Unloaded+=(_,_)=>Move(1);
    }
}

internal sealed partial class SettingsWindow
{
    private bool _saveSucceeded;
    private void ShowSaveSuccess()
    {
        _saveSucceeded=true;
        _save.Background=new SolidColorBrush(Color.FromRgb(0,134,91));
        _save.Content=new System.Windows.Shapes.Path{Data=Geometry.Parse("M1,6 L5,10 L13,1"),Stroke=Brushes.White,StrokeThickness=2.6,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=15,Height=13,Stretch=Stretch.Uniform};
        SetRailSaveFeedback(true);
        System.Windows.Automation.AutomationProperties.SetName(_save,LocalizedText.Get("设置已保存"));
    }
    private void ResetSaveFeedback()
    {
        if(!_saveSucceeded)return;_saveSucceeded=false;_save.Content=LocalizedText.Get("保存设置");_save.Background=new SolidColorBrush(Color.FromArgb(36,255,255,255));
        SetRailSaveFeedback(false);
        System.Windows.Automation.AutomationProperties.SetName(_save,LocalizedText.Get("保存设置"));
    }
}
