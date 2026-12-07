using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using DockForWindows.Services;
using MediaState=DockForWindows.Services.MediaState;

namespace DockForWindows.Views;

public sealed partial class DockWindow
{
    private readonly MediaControlService _dockMusicMedia=new();private DockMusicPlayer? _dockMusic;private MediaState? _dockMusicState;
    private readonly DispatcherTimer _musicPoll=new(){Interval=TimeSpan.FromSeconds(1)};private bool _musicReading,_musicAgain,_musicDisposed,_musicVolumeWriting;private double _musicVolumeDelta;private string? _musicVolumeApp;
    private double MusicLayoutReserve=>_dockMusic?.Allocated==true?Math.Max(0,_dockMusic.FullLength-_dockMusic.LayoutLength):0;
    private void UpdateMusicLight(){if(_dockMusic?.LightAmount>.001&&_dockMusic.IsLoaded&&_surface.IsLoaded&&_dockMusic.FindCommonVisualAncestor(_surface) is not null)_surface.SetMusicLight(_dockMusic.LightBrush,_dockMusic.LightBounds(_surface),_dockMusic.LightAmount);else _surface.SetMusicLight(null,Rect.Empty,0);}
    private void InitializeDockMusic()
    {
        _dockMusicMedia.Changed+=DockMusicChanged;_musicPoll.Tick+=async(_,_)=>await ReadDockMusic();
        Loaded+=async(_,_)=>{try{await _dockMusicMedia.Initialize();if(!_musicDisposed){await ReadDockMusic();_musicPoll.Start();}}catch(Exception ex){if(!_musicDisposed)_model.LogDiagnostic(LocalizedText.Get("程序坞音乐接入"),ex);}};
        Closed+=(_,_)=>{_musicDisposed=true;_musicPoll.Stop();_dockMusicMedia.Changed-=DockMusicChanged;_dockMusicMedia.Dispose();_dockMusic?.Dispose();};
    }
    private void DockMusicChanged(){if(!_musicDisposed&&!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(DispatcherPriority.Background,async()=>await ReadDockMusic());}
    private async Task ReadDockMusic()
    {
        if(_musicDisposed)return;if(_musicReading){_musicAgain=true;return;}_musicReading=true;
        try{
            var state=await _dockMusicMedia.Read();if(_musicDisposed)return;bool structural=state is not null&&_dockMusic?.Parent is null;_dockMusicState=state;
            if(structural)Rebuild();else _dockMusic?.Update(state);
            _dockMusic?.SetHostActive(!_hidden);
        }catch(Exception ex){if(!_musicDisposed){_dockMusicState=null;_dockMusic?.Update(null);_model.LogDiagnostic(LocalizedText.Get("读取程序坞音乐"),ex);}}
        finally{_musicReading=false;if(_musicAgain&&!_musicDisposed){_musicAgain=false;_ =ReadDockMusic();}}
    }
    private void AttachDockMusic()
    {
        if(_dockMusicState is null&&_dockMusic?.Allocated!=true)return;
        if(_dockMusic is null){
            _dockMusic=new DockMusicPlayer(async command=>{await _dockMusicMedia.Command(command);await ReadDockMusic();},ChangeDockMusicVolume,OpenDockMusicDetails,error=>_model.LogDiagnostic(LocalizedText.Get("程序坞播放器"),error));
            _dockMusic.LengthChanged+=()=>{DockStrip.SetMainLength(_dockMusic,_dockMusic.LayoutLength);};
            _dockMusic.Collapsed+=()=>{if(!_musicDisposed&&_dockMusicState is null)Rebuild();};DockStrip.SetIsMagnifiable(_dockMusic,false);
            _dockMusic.MouseEnter+=(_,_)=>CloseWindowPreviews();
            _dockMusic.LightChanged+=UpdateMusicLight;_dockMusic.LayoutUpdated+=(_,_)=>UpdateMusicLight();
        }
        _dockMusic.Configure(ViewSettings.IconSize,_strip.Vertical,ViewSettings.Animations&&!_palette.ReducedMotion,_palette.CornerRadius,_surface.CornerExponent);_strip.Children.Add(_dockMusic);DockStrip.SetMainLength(_dockMusic,_dockMusic.LayoutLength);_dockMusic.Update(_dockMusicState);
    }
    private void OpenDockMusicDetails(){if(_controlCenter?.IsVisible!=true)ToggleControlCenter();_controlCenter?.OpenMedia();}
    private async void ChangeDockMusicVolume(int delta)
    {
        if(_dockMusicState is null)return;
        string source=_dockMusicState.SourceApp;
        if(_musicVolumeApp!=source){_musicVolumeDelta=0;_musicVolumeApp=source;}
        _musicVolumeDelta+=delta/120d*2;if(_musicVolumeWriting)return;_musicVolumeWriting=true;
        try{
            while(!_musicDisposed&&_musicVolumeDelta!=0&&_dockMusicState is not null){
                source=_dockMusicState.SourceApp;var audio=await _dockMusicMedia.ReadPlayerVolume();
                if(source!=_dockMusicState?.SourceApp||source!=_musicVolumeApp){_musicVolumeDelta=0;break;}
                if(audio is null)throw new InvalidOperationException(LocalizedText.Get("播放器尚未建立可控制的音频会话。"));
                double value=Math.Clamp(audio.Volume+_musicVolumeDelta,0,100);_musicVolumeDelta=0;await _dockMusicMedia.SetPlayerVolume(value);
                if(_dockMusic is not null)_dockMusic.ToolTip=LocalizedText.Get("播放器音量")+$" · {value:0}%";
                await Task.Delay(24);
            }
        }catch(Exception ex){_musicVolumeDelta=0;if(!_musicDisposed){if(_dockMusic is not null)_dockMusic.ToolTip=ex.Message;_model.LogDiagnostic(LocalizedText.Get("程序坞播放器音量"),ex);}}
        finally{_musicVolumeWriting=false;}
    }
}
