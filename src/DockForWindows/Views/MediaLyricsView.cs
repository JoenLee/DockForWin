using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DockForWindows.Services;
using MediaState=DockForWindows.Services.MediaState;

namespace DockForWindows.Views;

internal sealed class MediaLyricsView : UserControl
{
    private readonly SingingLyricLine _single=new();
    private readonly Func<string,Task> _command;
    private readonly Func<bool> _motion;
    private MediaState? _media;private double _observed;private string? _error,_requested;private bool _rendering;private TimeSpan _rendered=TimeSpan.MinValue;
    internal bool SingleLine=>true;
    internal bool RenderingActive=>_rendering;
    internal MediaLyricsView(Func<string,Task> command,Func<bool>? motion=null)
    {
        _command=command;_motion=motion??(()=>SystemParameters.ClientAreaAnimation);Content=_single;
        Loaded+=(_,_)=>Sync();IsVisibleChanged+=(_,_)=>Sync();Unloaded+=(_,_)=>Stop();
        System.Windows.Automation.AutomationProperties.SetAutomationId(this,"media-synchronized-lyrics");
    }
    internal void Update(MediaState? state,string? error=null){_media=state;_error=error;_observed=ControlMotion.Now;if(IsVisible)Sync();}
    private void Sync()
    {
        if(!IsLoaded||!IsVisible){Stop();return;}
        Refresh();
        if(_media is {Lyrics:null,IsPending:false}&&_requested!=MediaLyricsService.Key(_media)){_requested=MediaLyricsService.Key(_media);_ = Request();}
        bool active=_media?.Playing==true&&_media.Duration>TimeSpan.Zero&&_media.Lyrics?.Lines.Count>0;
        if(active&&!_rendering){_rendering=true;CompositionTarget.Rendering+=Render;}else if(!active)Stop();
    }
    private async Task Request(){try{await _command("request-lyrics");}catch(Exception ex){if(IsLoaded){_error=ex.Message;Refresh();}}}
    private void Stop(){if(!_rendering)return;CompositionTarget.Rendering-=Render;_rendering=false;_rendered=TimeSpan.MinValue;}
    private void Render(object? sender,EventArgs e){if(e is RenderingEventArgs frame){if(frame.RenderingTime==_rendered)return;_rendered=frame.RenderingTime;}Refresh();}
    private void Refresh()
    {
        var media=_media;var lyrics=media?.Lyrics;string text;LyricLine? line=null;double at=0;double? end=null;
        if(media is null)text=LocalizedText.Get("未在播放");else if(media.IsPending)text=LocalizedText.Get("开始播放后显示歌词");else if(!string.IsNullOrWhiteSpace(_error))text=_error;else if(lyrics is null)text=LocalizedText.Get("正在查找歌词…");else if(lyrics.Instrumental)text=LocalizedText.Get("纯音乐");else if(lyrics.Lines.Count>0&&media.Duration>TimeSpan.Zero){
            at=MediaControlService.PositionAt(media.Position,media.Duration,media.Playing,media.PlaybackRate,ControlMotion.Now-_observed).TotalMilliseconds;
            int lo=0,hi=lyrics.Lines.Count-1,index=-1;while(lo<=hi){int mid=lo+(hi-lo)/2;if(lyrics.Lines[mid].At.TotalMilliseconds<=at){index=mid;lo=mid+1;}else hi=mid-1;}
            if(index>=0){line=lyrics.Lines[index];end=line.End?.TotalMilliseconds??(index+1<lyrics.Lines.Count?lyrics.Lines[index+1].At.TotalMilliseconds:media.Duration.TotalMilliseconds);}text=line?.Text??"♪";
        }else{text=string.IsNullOrWhiteSpace(lyrics.Plain)?LocalizedText.Get("暂无歌词"):lyrics.Plain.Split('\n',2)[0];}
        _single.Foreground=Foreground;_single.Update(line,text,at,_motion()&&SystemParameters.ClientAreaAnimation,end);ToolTip=lyrics?.Error;
    }
}
