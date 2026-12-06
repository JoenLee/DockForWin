// From Uiverse.io by zanina-yassine - https://uiverse.io/zanina-yassine/afraid-eel-50
// MIT License, Copyright (c) zanina-yassine (Yassine Zanina)
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DockForWindows.Views;

public static class SettingsSwitchMotion
{
    private const double SwitchSeconds=.2;
    private static readonly KeySpline SwitchEaseOut=new(0,0,.58,1);
    static SettingsSwitchMotion(){SwitchEaseOut.Freeze();}
    public static readonly DependencyProperty AccentProperty=DependencyProperty.RegisterAttached("Accent",typeof(Brush),typeof(SettingsSwitchMotion),new PropertyMetadata(null,(owner,_)=>{if(owner is CheckBox box)Update(box,false);}));
    public static Brush? GetAccent(DependencyObject owner)=>(Brush?)owner.GetValue(AccentProperty);
    public static void SetAccent(DependencyObject owner,Brush? value)=>owner.SetValue(AccentProperty,value);
    public static readonly DependencyProperty EnabledProperty=DependencyProperty.RegisterAttached("Enabled",typeof(bool),typeof(SettingsSwitchMotion),new PropertyMetadata(false,Changed));
    public static bool GetEnabled(DependencyObject owner)=>(bool)owner.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject owner,bool value)=>owner.SetValue(EnabledProperty,value);
    private static void Changed(DependencyObject owner,DependencyPropertyChangedEventArgs args)
    {
        if(owner is not CheckBox box)return;
        if((bool)args.NewValue){box.IsEnabledChanged+=EnabledChanged;box.Loaded+=Loaded;box.Unloaded+=Unloaded;box.Checked+=Toggled;box.Unchecked+=Toggled;}
        else{box.IsEnabledChanged-=EnabledChanged;box.Loaded-=Loaded;box.Unloaded-=Unloaded;box.Checked-=Toggled;box.Unchecked-=Toggled;Update(box,false);}
    }
    private static void Loaded(object sender,RoutedEventArgs args)=>Update((CheckBox)sender,false);
    // A switch that cannot be used keeps its position but loses the accent: blue only ever means "on and usable".
    private static void EnabledChanged(object sender,DependencyPropertyChangedEventArgs args)=>Update((CheckBox)sender,false);
    private static void Unloaded(object sender,RoutedEventArgs args)=>Update((CheckBox)sender,false);
    private static void Toggled(object sender,RoutedEventArgs args)=>Update((CheckBox)sender,true);
    private static void Update(CheckBox box,bool animate)
    {
        if(box.Template?.FindName("SwitchKnob",box) is not Border knob||box.Template.FindName("SwitchTrack",box) is not Border track)return;
        var transforms=(TransformGroup)knob.RenderTransform;
        if(transforms.IsFrozen||transforms.Children[0].IsFrozen||transforms.Children[1].IsFrozen){transforms=transforms.CloneCurrentValue();knob.RenderTransform=transforms;}
        var scale=(ScaleTransform)transforms.Children[0];var shift=(TranslateTransform)transforms.Children[1];
        bool enabled=box.IsChecked==true;knob.RenderTransformOrigin=new Point(enabled?1:0,.5);
        bool motion=animate&&box.IsLoaded&&SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
        // Travel = track width minus the knob and its inset on both sides.
        double width=double.IsNaN(track.Width)?track.ActualWidth:track.Width;
        double travel=Math.Max(0,width-knob.Width-knob.Margin.Left*2);
        if(motion){var movement=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(SwitchSeconds)};movement.KeyFrames.Add(new LinearDoubleKeyFrame(shift.X,KeyTime.FromTimeSpan(TimeSpan.Zero)));movement.KeyFrames.Add(new SplineDoubleKeyFrame(enabled?travel:0,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(SwitchSeconds)),SwitchEaseOut));shift.BeginAnimation(TranslateTransform.XProperty,movement,HandoffBehavior.SnapshotAndReplace);}
        else Move(shift,TranslateTransform.XProperty,enabled?travel:0,0);
        // The supplied transition translates the knob without changing its shape.
        Move(scale,ScaleTransform.ScaleXProperty,1,0);
        var brush=(SolidColorBrush)track.Background;if(brush.IsFrozen){brush=brush.CloneCurrentValue();track.Background=brush;}
        var off=box.TryFindResource("SettingsSwitchOff") as SolidColorBrush;var on=box.TryFindResource("SettingsAccent") as SolidColorBrush;
        var color=enabled&&box.IsEnabled?on?.Color??Color.FromRgb(0,122,255):off?.Color??Color.FromArgb(51,120,120,128);
        if(motion){var fill=new ColorAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(SwitchSeconds)};fill.KeyFrames.Add(new LinearColorKeyFrame(brush.Color,KeyTime.FromTimeSpan(TimeSpan.Zero)));fill.KeyFrames.Add(new SplineColorKeyFrame(color,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(SwitchSeconds)),SwitchEaseOut));brush.BeginAnimation(SolidColorBrush.ColorProperty,fill,HandoffBehavior.SnapshotAndReplace);}
        else{brush.BeginAnimation(SolidColorBrush.ColorProperty,null);brush.Color=color;}
    }
    internal static void Move(Animatable owner,DependencyProperty property,double target,double seconds)
    {
        if(seconds==0){owner.BeginAnimation(property,null);owner.SetValue(property,target);return;}
        owner.BeginAnimation(property,new DoubleAnimation(target,TimeSpan.FromSeconds(seconds)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}},HandoffBehavior.SnapshotAndReplace);
    }
}
