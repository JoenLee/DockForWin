using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using DockForWindows.Services;
using MediaState=DockForWindows.Services.MediaState;

namespace DockForWindows.Views;

internal sealed class DockMusicPlayer : FrameworkElement,IDisposable
{
    internal static readonly DependencyProperty OpenProgressProperty=DependencyProperty.Register(nameof(OpenProgress),typeof(double),typeof(DockMusicPlayer),new FrameworkPropertyMetadata(0d,(o,_)=>((DockMusicPlayer)o).ProgressChanged()));
    internal double OpenProgress=>(double)GetValue(OpenProgressProperty);
    internal double FullLength {get;private set;}=204;
    internal double LayoutLength=>FullLength*Math.Clamp(OpenProgress,0,1);
    internal bool Allocated=>_present||OpenProgress>.001;
    internal static readonly DependencyProperty PulseProperty=DependencyProperty.Register("Pulse",typeof(double),typeof(DockMusicPlayer),new PropertyMetadata(0d,(o,e)=>{var player=(DockMusicPlayer)o;player._halo.Opacity=(double)e.NewValue;player.LightChanged?.Invoke();}));
    internal Brush? LightBrush=>_halo.Stroke;
    internal double LightAmount=>_halo.MeanLevel*(double)GetValue(PulseProperty)*Math.Clamp(OpenProgress,0,1);
    internal Rect LightBounds(Visual relative)=>_card.TransformToVisual(relative).TransformBounds(new Rect(_card.RenderSize));
    private readonly MusicHalo _halo=new(){IsHitTestVisible=false,Stroke=Brushes.White,Opacity=0};
    private readonly Grid _rotation=new(),_card=new(){ClipToBounds=true,Background=Brushes.Transparent};
    private readonly ScaleTransform _collapse=new(0,1);
    private readonly MusicAmbience _ambience=new();private readonly Image _cover=new(){Stretch=Stretch.UniformToFill,Opacity=0,IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Left};
    private readonly MusicWaveView _wave=new();private readonly StackPanel _controls=new(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0),Opacity=0,IsHitTestVisible=false};
    private readonly Button _previous,_play,_next;
    private readonly Func<string,Task> _command;private readonly Action<int> _volume;private readonly Action _details;private readonly Action<Exception> _error;
    private MediaState? _state;private MusicAudioWaveform? _audio;private bool _present,_vertical,_animate=true,_hovered,_rendering,_hostActive=true,_disposed;private bool? _playingIcon;private double _iconSize=50,_last,_phase;private int _artVersion;private byte[]? _artBytes;
    private readonly float[] _samples=new float[21],_levels=new float[21];private readonly VisualCollection _children;
    private Brush _ink=Brushes.White;private string? _audioError;private double _pulse,_glowFloor;
    internal event Action? LightChanged;
    internal event Action? LengthChanged,Collapsed;
    internal DockMusicPlayer(Func<string,Task> command,Action<int> volume,Action details,Action<Exception> error)
    {
        _command=command;_volume=volume;_details=details;_error=error;Focusable=true;Cursor=Cursors.Hand;
        _card.RenderTransform=_collapse;_card.RenderTransformOrigin=new Point(.5,.5);_card.Children.Add(_ambience);_card.Children.Add(_cover);_card.Children.Add(_wave);
        var fade=new LinearGradientBrush(Colors.Black,Colors.Transparent,new Point(0,0),new Point(1,0));fade.Freeze();_cover.OpacityMask=fade;
        _previous=Transport("previous","Previous",LocalizedText.Get("上一首"));_play=Transport("toggle","Play",LocalizedText.Get("播放或暂停"));_next=Transport("next","Next",LocalizedText.Get("下一首"));
        _controls.Children.Add(_previous);_controls.Children.Add(_play);_controls.Children.Add(_next);_card.Children.Add(_controls);_halo.RenderTransform=_collapse;_halo.RenderTransformOrigin=new Point(.5,.5);_rotation.Children.Add(_halo);_rotation.Children.Add(_card);_children=new VisualCollection(this){_rotation};AddLogicalChild(_rotation);
        MouseEnter+=(_,_)=>SetHovered(true);MouseLeave+=(_,_)=>SetHovered(false);GotKeyboardFocus+=(_,_)=>{if(Keyboard.IsKeyDown(Key.Tab))SetHovered(true);};LostKeyboardFocus+=(_,_)=>{if(!IsMouseOver)SetHovered(false);};
        PreviewMouseWheel+=(_,e)=>{if(_state is null)return;_volume(e.Delta);e.Handled=true;};
        MouseLeftButtonUp+=(_,e)=>{if(e.Handled)return;_details();e.Handled=true;};
        Loaded+=(_,_)=>SyncActivity();Unloaded+=(_,_)=>StopActivity();IsVisibleChanged+=(_,_)=>SyncActivity();
        AutomationProperties.SetAutomationId(this,"dock-music-player");AutomationProperties.SetName(this,LocalizedText.Get("音乐播放器"));
    }
    protected override int VisualChildrenCount=>1;
    protected override AutomationPeer OnCreateAutomationPeer()=>new PlayerPeer(this);
    private sealed class PlayerPeer(DockMusicPlayer owner):FrameworkElementAutomationPeer(owner){protected override string GetClassNameCore()=>nameof(DockMusicPlayer);protected override AutomationControlType GetAutomationControlTypeCore()=>AutomationControlType.Group;}
    protected override Visual GetVisualChild(int index)=>index==0?_rotation:throw new ArgumentOutOfRangeException(nameof(index));
    internal void Configure(double iconSize,bool vertical,bool animate,double radius=80,double exponent=0)
    {
        _iconSize=iconSize;FullLength=(iconSize*3.8+12)*.66;_vertical=vertical;_animate=animate;
        _card.Width=FullLength-12;_card.Height=iconSize+8;_cover.Width=_cover.Height=_card.Height;_rotation.LayoutTransform=vertical?new RotateTransform(90):Transform.Identity;
        _halo.Width=_card.Width;_halo.Height=_card.Height;
        _wave.Margin=new Thickness(8,6,8,6);SetCorners(radius,exponent);
        foreach(var button in new[]{_previous,_play,_next}){double side=Math.Min(24,Math.Max(14,iconSize-26));button.Width=button.Height=side;button.LayoutTransform=vertical?new RotateTransform(-90):Transform.Identity;}
        if(!animate)ControlMotion.Stop(this,OpenProgressProperty,_present?1:0);InvalidateMeasure();SyncActivity();
    }
    internal void SetCorners(double radius,double exponent){_card.Clip=DockSurface.CreateGeometry(new Size(_card.Width,_card.Height),radius,exponent:exponent);_halo.Data=_card.Clip;}
    internal void Update(MediaState? state)
    {
        bool next=state is not null;_state=state;
        if(next){_previous.IsEnabled=state!.CanPrevious;_play.IsEnabled=state.CanPlay;_next.IsEnabled=state.CanNext;if(_playingIcon!=state.Playing){_playingIcon=state.Playing;_play.Content=Glyph(state.Playing?"Pause":"Play");}ToolTip=state.Title+(state.Artist.Length>0?" · "+state.Artist:"");
            if(!ReferenceEquals(_artBytes,state.Artwork)){_artBytes=state.Artwork;_ =UpdateArtwork(state.Artwork,++_artVersion);}
        }
        if(_present!=next){_present=next;if(!_animate)ControlMotion.Stop(this,OpenProgressProperty,next?1:0);else ControlMotion.To(this,OpenProgressProperty,next?1:0,speed:1.5,completed:()=>{if(!_present&&OpenProgress<.002)Collapsed?.Invoke();});if(!_animate&&!next)Collapsed?.Invoke();}
        if(state?.Playing!=true){Array.Clear(_levels);_wave.SetLevels(_levels);}SyncActivity();
    }
    internal void SetHostActive(bool active){_hostActive=active;SyncActivity();}
    private void ProgressChanged(){_collapse.ScaleX=Math.Clamp(OpenProgress,0,1);InvalidateMeasure();LengthChanged?.Invoke();LightChanged?.Invoke();}
    protected override Size MeasureOverride(Size available){_rotation.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));return _vertical?new Size(_iconSize+12,LayoutLength):new Size(LayoutLength,_iconSize+12);}
    protected override Size ArrangeOverride(Size size){_rotation.Arrange(new Rect(_vertical?2:(size.Width-_rotation.DesiredSize.Width)/2,_vertical?(size.Height-_rotation.DesiredSize.Height)/2:-1,_rotation.DesiredSize.Width,_rotation.DesiredSize.Height));return size;}
    private Button Transport(string command,string glyph,string name)
    {
        var chrome=new FrameworkElementFactory(typeof(Border));chrome.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetBinding(ContentPresenter.ContentProperty,new Binding("Content"){RelativeSource=RelativeSource.TemplatedParent});content.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);content.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);chrome.AppendChild(content);
        var template=new ControlTemplate(typeof(Button)){VisualTree=chrome};var disabled=new Trigger{Property=IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(OpacityProperty,.3));template.Triggers.Add(disabled);
        var button=new Button{Content=Glyph(glyph),Template=template,Margin=new Thickness(4,0,4,0),ToolTip=name,Focusable=true};AutomationProperties.SetName(button,name);AutomationProperties.SetAutomationId(button,"dock-music-"+command);
        button.Click+=async(_,e)=>{e.Handled=true;try{await _command(command);}catch(Exception ex){Report(ex);}};
        var scale=new ScaleTransform(1,1);button.RenderTransform=scale;button.RenderTransformOrigin=new Point(.5,.5);void Hover(double value){foreach(var property in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty}){if(_animate)ControlMotion.To(scale,property,value,speed:2.4);else ControlMotion.Stop(scale,property,value);}}
        button.MouseEnter+=(_,_)=>Hover(1.1);button.MouseLeave+=(_,_)=>Hover(1);return button;
    }
    private ControlCenterIcon Glyph(string name)=>new(name){Width=13,Height=14,Brush=_ink,IsHitTestVisible=false};
    internal void SetHovered(bool hovered)
    {
        _hovered=hovered;_controls.IsHitTestVisible=hovered;KeyboardNavigation.SetTabNavigation(_controls,hovered?KeyboardNavigationMode.Continue:KeyboardNavigationMode.None);
        foreach(var (element,opacity) in new (UIElement,double)[]{(_wave,hovered?0:1),(_controls,hovered?1:0)}){if(_animate)ControlMotion.To(element,OpacityProperty,opacity,speed:1.8);else ControlMotion.Stop(element,OpacityProperty,opacity);}
    }
    private async Task UpdateArtwork(byte[]? bytes,int version)
    {
        try{var decoded=await Task.Run(()=>MusicArtwork.Decode(bytes));if(_disposed||version!=_artVersion)return;_cover.Source=decoded.Image;_ambience.SetPalette(decoded.Colors);var c=decoded.Colors[0];_ink=Brushes.White;var colors=decoded.Colors.Select(c=>Color.FromRgb((byte)(c.R+(255-c.R)*.25),(byte)(c.G+(255-c.G)*.25),(byte)(c.B+(255-c.B)*.25))).ToArray();var gradient=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),GradientStops=new GradientStopCollection{new(colors[0],0),new(colors[1],.5),new(colors[2],1)}};gradient.Freeze();_wave.SetInk(gradient);var emission=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0),GradientStops=new GradientStopCollection{new(MusicArtwork.Emission(decoded.Colors[0]),0),new(MusicArtwork.Emission(decoded.Colors[1]),.5),new(MusicArtwork.Emission(decoded.Colors[2]),1)}};emission.Freeze();_halo.Stroke=emission;LightChanged?.Invoke();foreach(var button in new[]{_previous,_play,_next})if(button.Content is ControlCenterIcon icon)icon.Brush=_ink;}catch(Exception ex){if(!_disposed&&version==_artVersion){_cover.Source=null;_ambience.SetPalette(MusicArtwork.Decode(null).Colors);Report(ex);}}
    }
    private void SyncActivity()
    {
        bool run=IsLoaded&&IsVisible&&_hostActive&&_present&&_state?.Playing==true&&_animate&&!_disposed;
        if(run){_audio??=new MusicAudioWaveform();_audio.SetSource(_state!.SourceApp);if(!_rendering){_pulse=0;_halo.ResetPulse();ControlMotion.Stop(this,PulseProperty,1);_last=ControlMotion.Now;CompositionTarget.Rendering+=Frame;_rendering=true;}}
        else StopActivity();
    }
    private void StopActivity(){if(_rendering){CompositionTarget.Rendering-=Frame;_rendering=false;}_audio?.Dispose();_audio=null;_pulse=0;_glowFloor=0;if((double)GetValue(PulseProperty)>0){if(!_disposed&&IsLoaded&&IsVisible&&_hostActive&&_animate)ControlMotion.To(this,PulseProperty,0,speed:1.8);else ControlMotion.Stop(this,PulseProperty,0);}}
    private void Frame(object? sender,EventArgs e)
    {
        double now=ControlMotion.Now,dt=Math.Clamp(now-_last,0,.05);if(dt<1d/60)return;_last=now;_phase+=dt;
        _audio?.CopyTo(_samples);double energy=0;for(int i=0;i<_levels.Length;i++){float target=(float)(Math.Min(1,Math.Log(1+_samples[i]*18)/Math.Log(19)*1.18));_levels[i]+=(target-_levels[i])*(float)(1-Math.Exp(-dt*(target>_levels[i]?18:7)));energy+=_levels[i];}
        _wave.SetLevels(_levels);_ambience.Tick(_phase,energy/_levels.Length);
        UpdateGlow(energy/_levels.Length,_levels.Max(),dt);
        if(_audio?.Error!=_audioError){_audioError=_audio?.Error;ToolTip=(_state?.Title??"")+(_audioError is null?"":"\n"+_audioError);}
    }
    internal void UpdateGlow(double mean,double peak,double dt){dt=Math.Clamp(dt,0,.05);double energy=Math.Clamp(mean*2+peak*.7,0,1);_glowFloor+=(energy-_glowFloor)*(1-Math.Exp(-dt*.9));double target=Math.Clamp(energy*.12+Math.Max(0,energy-_glowFloor)*5.5,0,1);_pulse+=(target-_pulse)*(1-Math.Exp(-dt*(target>_pulse?6:3.5)));_halo.UpdatePulse(_pulse,dt);if((double)GetValue(PulseProperty)!=1)ControlMotion.Stop(this,PulseProperty,1);else LightChanged?.Invoke();}
    private void Report(Exception ex){ToolTip=ex.Message;_error(ex);}
    public void Dispose(){if(_disposed)return;_disposed=true;++_artVersion;StopActivity();_audio?.Dispose();ControlMotion.Stop(this,OpenProgressProperty,0);}
}

internal sealed class MusicHalo : FrameworkElement
{
    private Geometry? _data;private Brush? _stroke;private Pen[] _pens=Array.Empty<Pen>();
    private readonly double[] _times=new double[128],_values=new double[128],_edges=new double[4];private int _cursor,_count;private double _time;
    private readonly LinearGradientBrush[] _masks={Mask(new Point(0,0),new Point(0,1)),Mask(new Point(1,0),new Point(0,0)),Mask(new Point(0,1),new Point(0,0)),Mask(new Point(0,0),new Point(1,0))};
    internal MusicHalo()=>ResetPulse();
    private static LinearGradientBrush Mask(Point start,Point end){var brush=new LinearGradientBrush{StartPoint=start,EndPoint=end,GradientStops=new GradientStopCollection{new(Colors.White,0),new(Colors.Transparent,.65),new(Colors.Transparent,1)}};brush.Freeze();return brush;}
    internal ReadOnlySpan<double> EdgeLevels=>_edges;
    internal double MeanLevel=>(_edges[0]+_edges[1]+_edges[2]+_edges[3])/4;
    internal void ResetPulse(){_cursor=_count=0;_time=0;Array.Fill(_edges,.18);InvalidateVisual();}
    internal void UpdatePulse(double pulse,double dt){_time+=Math.Max(0,dt);_times[_cursor]=_time;_values[_cursor]=Math.Clamp(pulse,0,1);_cursor=(_cursor+1)%_times.Length;_count=Math.Min(_count+1,_times.Length);for(int edge=0;edge<4;edge++)_edges[edge]=.18+.82*At(_time-edge*.1);InvalidateVisual();}
    private double At(double target){int newer=(_cursor-1+_times.Length)%_times.Length;for(int i=0;i<_count;i++){int index=(_cursor-1-i+_times.Length)%_times.Length;if(_times[index]<=target+1e-9){double span=_times[newer]-_times[index];return span<=0?_values[index]:_values[index]+(_values[newer]-_values[index])*Math.Clamp((target-_times[index])/span,0,1);}newer=index;}return 0;}
    internal Geometry? Data{get=>_data;set{_data=value;InvalidateVisual();}}
    internal Brush? Stroke{get=>_stroke;set{_stroke=value;_pens=new Pen[11];for(int i=0;i<_pens.Length;i++){var pen=new Pen(value,22-i*2);if(pen.CanFreeze)pen.Freeze();_pens[i]=pen;}InvalidateVisual();}}
    protected override void OnRender(DrawingContext dc){if(_data is null)return;for(int edge=0;edge<4;edge++){dc.PushOpacity(_edges[edge]);dc.PushOpacityMask(_masks[edge]);for(int i=0;i<_pens.Length;i++){dc.PushOpacity(.016+i*i*.0025);dc.DrawGeometry(null,_pens[i],_data);dc.Pop();}dc.Pop();dc.Pop();}}
}

internal sealed class MusicWaveView : FrameworkElement
{
    private readonly float[] _levels=new float[17];private Brush _ink=new SolidColorBrush(Color.FromArgb(220,255,255,255));
    internal void SetInk(Brush ink){_ink=ink;InvalidateVisual();}
    internal void SetLevels(float[] values){for(int i=0;i<_levels.Length;i++)_levels[i]=values[(int)Math.Round(i*(values.Length-1d)/(_levels.Length-1))];InvalidateVisual();}
    protected override void OnRender(DrawingContext dc){double w=ActualWidth,h=ActualHeight;if(w<=0||h<=0)return;double span=w*.82,step=span/_levels.Length,width=Math.Min(3.5,step*.65),left=(w-span)/2;int middle=_levels.Length/2;for(int i=0;i<_levels.Length;i++){int distance=Math.Abs(i-middle),band=distance==0?0:distance*2-(i<middle?1:0);double taper=Math.Pow(Math.Sin(Math.PI*(i+.5)/_levels.Length),.65);double height=2+_levels[band]*Math.Max(0,h*.78-2)*taper;dc.DrawRoundedRectangle(_ink,null,new Rect(left+i*step+(step-width)/2,(h-height)/2,width,height),width/2,width/2);}}
}
