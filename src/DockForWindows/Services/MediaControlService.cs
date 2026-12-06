using System;
using System.Threading.Tasks;
using Windows.Media.Control;
using Windows.UI.Shell;
using Windows.Foundation.Metadata;

namespace DockForWindows.Services;

public sealed record MediaState(string Title,string Artist,bool Playing,bool CanPlay,bool CanPrevious,bool CanNext,byte[]? Artwork,TimeSpan Position,TimeSpan Duration,bool CanSeek,double PlaybackRate=1)
{
    public string Album {get;init;}="";
    public string SourceApp {get;init;}="";
    public bool CanShuffle {get;init;}
    public bool CanRepeat {get;init;}
    public bool? Shuffle {get;init;}
    public MediaLyrics? Lyrics {get;init;}
    public bool CanDesktopLyrics {get;init;}
    public bool IsPending {get;init;}
    public long? SongId {get;init;}
    public Windows.Media.MediaPlaybackAutoRepeatMode? Repeat {get;init;}
}
public sealed class MediaControlService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _disposed;private string? _artKey;private byte[]? _artwork;
    private Task? _initializing;private string? _lyricsKey;private MediaLyrics? _lyrics;private int _lyricsVersion;private bool _lyricsRequested;private string? _currentSource;
    // Set after a seek the player accepted. Some players (seen with Apple Music) move playback but republish
    // their timeline late, so a plain re-read snaps the bar back to the old position until they catch up.
    private (TimeSpan Target,DateTimeOffset At,string Track)? _seekAnchor;
    public static readonly TimeSpan SeekAnchorLifetime=TimeSpan.FromSeconds(3);
    public event Action? Changed;
    public Task Initialize()=>_initializing??=InitializeCore();
    private async Task InitializeCore(){var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();if(_disposed)return;_manager=manager;_manager.CurrentSessionChanged+=SessionChanged;_manager.SessionsChanged+=SessionsChanged;Bind();}
    private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender,CurrentSessionChangedEventArgs args){Bind();Changed?.Invoke();}
    private void SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender,SessionsChangedEventArgs args){Bind();Changed?.Invoke();}
    private void Bind()
    {
        if(_session is not null){_session.MediaPropertiesChanged-=PropertiesChanged;_session.PlaybackInfoChanged-=PlaybackChanged;_session.TimelinePropertiesChanged-=TimelineChanged;}
        _artKey=null;_artwork=null;_session=_manager?.GetCurrentSession();
        if(_manager is not null){var sessions=_manager.GetSessions();if(_session is not null&&!System.Linq.Enumerable.Any(sessions,s=>s.SourceAppUserModelId==_session.SourceAppUserModelId))_session=null;if(_session is null)_session=System.Linq.Enumerable.FirstOrDefault(sessions,s=>s.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)??System.Linq.Enumerable.FirstOrDefault(sessions);}
        if(_session is not null){_session.MediaPropertiesChanged+=PropertiesChanged;_session.PlaybackInfoChanged+=PlaybackChanged;_session.TimelinePropertiesChanged+=TimelineChanged;}
    }
    private void PropertiesChanged(GlobalSystemMediaTransportControlsSession sender,MediaPropertiesChangedEventArgs args){_artKey=null;Changed?.Invoke();}
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender,PlaybackInfoChangedEventArgs args)=>Changed?.Invoke();
    private void TimelineChanged(GlobalSystemMediaTransportControlsSession sender,TimelinePropertiesChangedEventArgs args)=>Changed?.Invoke();
    public async Task<MediaState?> Read()
    {
        var session=_session;if(session is null){var pending=await MediaPlayerAdapters.RunningPlayer();_currentSource=pending?.SourceApp;return pending;}var properties=await session.TryGetMediaPropertiesAsync();var playback=session.GetPlaybackInfo();_currentSource=session.SourceAppUserModelId;
        // A closing session or a minimal provider can return no properties/playback info at all.
        if(properties is null||playback is null)return null;var controls=playback.Controls;
        string key=session.SourceAppUserModelId+properties.Title+properties.Artist;
        if(key!=_artKey)
        {
            _artKey=key;_artwork=null;
            if(properties.Thumbnail is not null)
            {
                try{using var stream=await properties.Thumbnail.OpenReadAsync();uint size=(uint)Math.Min(stream.Size,2*1024*1024);
                using var input=stream.GetInputStreamAt(0);using var reader=new Windows.Storage.Streams.DataReader(input);
                uint count=await reader.LoadAsync(size);var bytes=new byte[count];reader.ReadBytes(bytes);_artwork=bytes;}catch(Exception){/* A broken cover must not hide a working media session. */}
            }
        }
        var timeline=session.GetTimelineProperties();bool playing=playback.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        double rate=playback.PlaybackRate??1;
        // Some players publish no timeline: report an unknown duration (no seeking, no invented progress).
        var duration=timeline is null?TimeSpan.Zero:timeline.EndTime-timeline.StartTime;
        if(duration<TimeSpan.Zero)duration=TimeSpan.Zero;
        double elapsed=timeline is not null&&playing&&timeline.LastUpdatedTime.Year>=2000?Math.Max(0,(DateTimeOffset.UtcNow-timeline.LastUpdatedTime).TotalSeconds):0;
        var position=timeline is null?TimeSpan.Zero:PositionAt(timeline.Position-timeline.StartTime,duration,playing,rate,elapsed);
        if(_seekAnchor is {} anchor){
            var age=DateTimeOffset.UtcNow-anchor.At;
            bool republished=timeline is not null&&timeline.LastUpdatedTime>=anchor.At;
            if(republished||age>SeekAnchorLifetime||anchor.Track!=key)_seekAnchor=null;
            else position=PositionAt(anchor.Target,duration,playing,rate,age.TotalSeconds);
        }
        string artist=properties.Artist??"",album=properties.AlbumTitle??"";
        if(MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.AppleMusic&&artist.IndexOf(" — ",StringComparison.Ordinal) is int split&&split>0&&(album.Length==0||album==artist[(split+3)..])){album=artist[(split+3)..];artist=artist[..split];}
        var state=new MediaState(properties.Title??"",artist,playing,controls?.IsPlayPauseToggleEnabled==true,controls?.IsPreviousEnabled==true,controls?.IsNextEnabled==true,_artwork,position,duration,(controls?.IsPlaybackPositionEnabled==true||MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.QqMusic)&&duration>TimeSpan.Zero,rate){Album=album,SourceApp=session.SourceAppUserModelId,CanShuffle=controls?.IsShuffleEnabled==true,CanRepeat=controls?.IsRepeatEnabled==true,Shuffle=playback.IsShuffleActive,Repeat=playback.AutoRepeatMode,CanDesktopLyrics=MediaPlayerAdapters.HasDesktopLyrics(session.SourceAppUserModelId)};
        if(MediaPlayerAdapters.Identify(state.SourceApp)==MediaPlayerKind.Netease){var native=await NeteasePlaybackReader.Read();if(native is not null&&NeteasePlaybackReader.Matches(native,state)){state=state with{SongId=native.SongId,Album=string.IsNullOrWhiteSpace(state.Album)?native.Album:state.Album,Position=native.Position,Duration=native.Duration>TimeSpan.Zero?native.Duration:state.Duration};state=state with{CanSeek=controls?.IsPlaybackPositionEnabled==true&&state.Duration>TimeSpan.Zero};}}
        string lyricKey=MediaLyricsService.Key(state);if(_lyricsKey!=lyricKey){_lyricsKey=lyricKey;_lyrics=null;int version=System.Threading.Interlocked.Increment(ref _lyricsVersion);if(_lyricsRequested)_ =LoadLyrics(state,version);}
        return state with{Lyrics=_lyrics};
    }
    private async Task LoadLyrics(MediaState state,int version){var value=await MediaLyricsService.Get(state).ConfigureAwait(false);if(!_disposed&&version==System.Threading.Volatile.Read(ref _lyricsVersion)){_lyrics=value;Changed?.Invoke();}}
    public Task<AudioState?> ReadPlayerVolume(){string? source=_currentSource;return Task.Run(()=>source is null?null:PlayerAudioService.Read(source)?.Audio);}
    public Task SetPlayerVolume(double percent){string source=_currentSource??throw new InvalidOperationException(LocalizedText.Get("没有可控制的播放器。"));return Task.Run(()=>PlayerAudioService.SetVolume(source,percent));}
    public static TimeSpan PositionAt(TimeSpan position,TimeSpan duration,bool playing,double rate,double elapsed)=>TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds+(playing?Math.Max(0,elapsed)*rate:0),0,Math.Max(0,duration.TotalSeconds)));
    public async Task Command(string command)
    {
        if(command=="request-lyrics"){_lyricsRequested=true;var state=await Read();if(state is not null)_ =LoadLyrics(state,System.Threading.Interlocked.Increment(ref _lyricsVersion));return;}
        if(command=="lyrics"){MediaPlayerAdapters.DesktopLyrics(_currentSource??"");return;}
        var session=_session??throw new InvalidOperationException(LocalizedText.Get("没有支持系统媒体控制的播放器。"));
        if(_currentSource is not null&&_currentSource!=session.SourceAppUserModelId)throw new InvalidOperationException(LocalizedText.Get("当前播放器已切换，请重试。"));
        var info=session.GetPlaybackInfo();
        bool result=command switch{"previous"=>await session.TrySkipPreviousAsync(),"next"=>await session.TrySkipNextAsync(),"toggle" or "play"=>await session.TryTogglePlayPauseAsync(),"shuffle"=>await session.TryChangeShuffleActiveAsync(info.IsShuffleActive!=true),"repeat"=>await session.TryChangeAutoRepeatModeAsync(info.AutoRepeatMode==Windows.Media.MediaPlaybackAutoRepeatMode.None?Windows.Media.MediaPlaybackAutoRepeatMode.List:Windows.Media.MediaPlaybackAutoRepeatMode.None),_=>throw new ArgumentException("Unknown media command",nameof(command))};
        if(!result)throw new InvalidOperationException(LocalizedText.Get("播放器拒绝了此控制操作。"));
    }
    public static bool? ReadFocus()=>ApiInformation.IsTypePresent("Windows.UI.Shell.FocusSessionManager")&&FocusSessionManager.IsSupported?FocusSessionManager.GetDefault().IsFocusActive:null;
    public async Task Seek(TimeSpan position)
    {
        var session=_session??throw new InvalidOperationException(LocalizedText.Get("没有正在播放的媒体。"));
        if(_currentSource is not null&&_currentSource!=session.SourceAppUserModelId)throw new InvalidOperationException(LocalizedText.Get("当前播放器已切换，请重试。"));
        var timeline=session.GetTimelineProperties();var start=timeline?.StartTime??TimeSpan.Zero;
        var duration=timeline is null?TimeSpan.Zero:timeline.EndTime-start;
        if(duration<=TimeSpan.Zero&&MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.Netease){var native=await NeteasePlaybackReader.Read();var current=await session.TryGetMediaPropertiesAsync();if(native is not null&&native.Title==current?.Title)duration=native.Duration;}
        if(duration<=TimeSpan.Zero)throw new InvalidOperationException(LocalizedText.Get("播放器未提供可跳转的时间线。"));
        position=TimeSpan.FromTicks(Math.Clamp(position.Ticks,0,duration.Ticks));
        bool accepted=await session.TryChangePlaybackPositionAsync((position+start).Ticks);
        if(MediaPlayerAdapters.Identify(session.SourceAppUserModelId)==MediaPlayerKind.QqMusic)accepted=await Task.Run(()=>MediaPlayerAdapters.SeekQq(position))||accepted;
        if(!accepted)throw new InvalidOperationException(LocalizedText.Get("播放器不支持跳转。"));
        var properties=await session.TryGetMediaPropertiesAsync();
        _seekAnchor=(position,DateTimeOffset.UtcNow,session.SourceAppUserModelId+properties?.Title+properties?.Artist);
    }
    public void Dispose(){_disposed=true;System.Threading.Interlocked.Increment(ref _lyricsVersion);if(_manager is not null){_manager.CurrentSessionChanged-=SessionChanged;_manager.SessionsChanged-=SessionsChanged;}if(_session is not null){_session.MediaPropertiesChanged-=PropertiesChanged;_session.PlaybackInfoChanged-=PlaybackChanged;_session.TimelinePropertiesChanged-=TimelineChanged;}_session=null;_manager=null;_artwork=null;}
}
