using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Runtime.InteropServices;

namespace DockForWindows.Services;

// Read-only playback events, adapted from Daozai's netease_playback.rs (MIT; notice in docs).
internal sealed class NeteasePlaybackReader
{
    internal sealed record Snapshot(long SongId,string Title,string Artist,string Album,TimeSpan Position,TimeSpan Duration,bool Playing);
    private static readonly object Gate=new();private static readonly NeteasePlaybackReader Shared=new();private static long _lastPoll;
    private static readonly string LogPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetEase","CloudMusic","cloudmusic.elog");
    private long _offset,_songId,_order;private uint _pid;private string _carry="",_title="",_artist="",_album="";private double _position,_duration,_observed;private bool _playing,_ready;
    private long _lookupId,_lookupAt;
    private readonly Decoder _decoder=Encoding.UTF8.GetDecoder();private byte[] _prefix=Array.Empty<byte>();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern nint FindWindow(string className,string? title);
    internal static Task<Snapshot?> Read()=>Task.Run(()=>{lock(Gate){try{long now=Environment.TickCount64;if(now-_lastPoll>=200){_lastPoll=now;Shared.Poll();}return Shared.Current();}catch(Exception ex)when(ex is System.ComponentModel.Win32Exception or InvalidOperationException){Shared._ready=false;return null;}}});
    private static double Clock=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    internal static byte Decode(byte value){int high=value>>4,low=value&15;return (byte)(((high^((low+8)&15))<<4)|((value>>6)<<2)|(~high&3));}
    internal Snapshot? Current()=>_ready&&_songId>0?new(_songId,_title,_artist,_album,TimeSpan.FromSeconds(Math.Clamp(_position+(_playing?Math.Max(0,Clock-_observed):0),0,_duration>0?_duration:86400)),TimeSpan.FromSeconds(_duration),_playing):null;
    private void Poll()
    {
        uint pid=0;nint window=FindWindow("OrpheusBrowserHost",null);if(window!=0)NativeMethods.GetWindowThreadProcessId(window,out pid);
        if(pid>0){using var identity=Process.GetProcessById((int)pid);if(!identity.ProcessName.Equals("cloudmusic",StringComparison.OrdinalIgnoreCase))pid=0;}
        if(pid==0){var processes=Process.GetProcessesByName("cloudmusic");try{foreach(var process in processes){try{if(process.MainWindowHandle!=0){pid=(uint)process.Id;break;}}catch(InvalidOperationException){}}}finally{foreach(var process in processes)process.Dispose();}}
        if(pid==0){_pid=0;_ready=false;return;}
        if(_pid!=pid){_pid=pid;_offset=0;_carry="";_songId=_order=_lookupId=0;_ready=false;_prefix=Array.Empty<byte>();_decoder.Reset();}
        try{using var stream=new FileStream(LogPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);var prefix=new byte[(int)Math.Min(64,stream.Length)];stream.ReadExactly(prefix);if(stream.Length<_offset||prefix.Length<_prefix.Length||!prefix.AsSpan(0,_prefix.Length).SequenceEqual(_prefix)){_offset=0;_carry="";_ready=false;_order=0;_decoder.Reset();}_prefix=prefix;
            bool replay=_offset==0;long start=Math.Max(_offset,stream.Length-4*1024*1024);stream.Position=start;int count=(int)(stream.Length-start);if(count==0){FillFromQueue();return;}var bytes=new byte[count];stream.ReadExactly(bytes);_offset=stream.Position;for(int i=0;i<count;i++)bytes[i]=Decode(bytes[i]);var chars=new char[count+2];int charCount=_decoder.GetChars(bytes.AsSpan(),chars.AsSpan(),false);string text=_carry+new string(chars,0,charCount);int lineStart=0;if(start>0&&replay){int first=text.IndexOf('\n');lineStart=first<0?text.Length:first+1;}
            int end;while((end=text.IndexOf('\n',lineStart))>=0){if(end-lineStart<=262144)ApplyLine(text.Substring(lineStart,end-lineStart),pid,replay);lineStart=end+1;}_carry=text.Length-lineStart<=262144?text[lineStart..]:"";FillFromQueue();
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){_ready=false;}
    }
    private void FillFromQueue()
    {
        if(_songId<=0||(_title.Length>0&&_duration>0)||(_lookupId==_songId&&Environment.TickCount64-_lookupAt<5000))return;_lookupId=_songId;_lookupAt=Environment.TickCount64;
        string root=Path.Combine(Path.GetDirectoryName(LogPath)!,"webdata","file");foreach(var pair in new[]{("playingList","list"),("fmPlay","queue")}){
            try{using var stream=new FileStream(Path.Combine(root,pair.Item1),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);if(stream.Length>256*1024*1024)continue;var found=FindQueueTrack(stream,pair.Item2,_songId);if(found is {} track){_title=track.Title;_artist=track.Artist;_album=track.Album;_duration=track.Duration.TotalSeconds;if(_duration>0)return;}}catch(Exception ex)when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException){}
        }
    }
    internal static Snapshot? FindQueueTrack(Stream stream,string arrayName,long id)
    {
        var buffer=new byte[65536];int length=0;bool last=false,inArray=false,wanted=false;var state=new JsonReaderState(new JsonReaderOptions{MaxDepth=24});
        while(true){if(length==buffer.Length){if(buffer.Length>=1024*1024)return null;Array.Resize(ref buffer,buffer.Length*2);}int read=stream.Read(buffer,length,buffer.Length-length);length+=read;last=read==0;var reader=new Utf8JsonReader(buffer.AsSpan(0,length),last,state);
            while(true){var before=reader;if(!reader.Read())break;
                if(reader.TokenType==JsonTokenType.PropertyName&&reader.CurrentDepth==1)wanted=reader.ValueTextEquals(arrayName);
                else if(reader.TokenType==JsonTokenType.StartArray&&reader.CurrentDepth==1&&wanted)inArray=true;
                else if(reader.TokenType==JsonTokenType.EndArray&&reader.CurrentDepth==1)inArray=false;
                else if(inArray&&reader.TokenType==JsonTokenType.StartObject&&reader.CurrentDepth==2){if(!JsonDocument.TryParseValue(ref reader,out var document)){reader=before;break;}using(document){var track=document.RootElement;if(track.TryGetProperty("track",out var nested))track=nested;if(!track.TryGetProperty("id",out var key)||!long.TryParse(key.ToString(),out long song)||song!=id)continue;
                    string title=track.TryGetProperty("name",out var name)?name.GetString()??"":"",artist="",album="";double duration=0;
                    if(track.TryGetProperty("artists",out var artists)&&artists.ValueKind==JsonValueKind.Array)artist=string.Join("/",artists.EnumerateArray().Select(a=>a.TryGetProperty("name",out var n)?n.GetString():""));
                    if(track.TryGetProperty("album",out var record)&&record.TryGetProperty("name",out var n))album=n.GetString()??"";
                    if(track.TryGetProperty("duration",out var time)&&time.TryGetDouble(out double ms)&&double.IsFinite(ms)&&ms>0&&ms<86400000)duration=ms/1000;
                    return new(song,title,artist,album,TimeSpan.Zero,TimeSpan.FromSeconds(duration),false);
                }}
            }
            int used=(int)reader.BytesConsumed;state=reader.CurrentState;if(used>0){Buffer.BlockCopy(buffer,used,buffer,0,length-used);length-=used;}if(last)return null;
        }
    }
    internal void ApplyLine(string line,uint pid,bool replay=false)
    {
        try{
            int close=line.IndexOf(']');if(close<0||!line.StartsWith('['))return;var header=line[1..close].Split(':');if(header.Length<4||!uint.TryParse(header[0],out uint owner)||owner!=pid||!long.TryParse(header[3],out long order)||order<_order)return;
            int marker=line.IndexOf("【playing】,",close,StringComparison.Ordinal);if(marker<0)return;string body=line[(marker+10)..].Trim();if(!body.StartsWith('"'))return;int comma=body.IndexOf("\",");if(comma<1)return;string kind=body[1..comma],args=body[(comma+2)..];double observed=Clock;
            if(replay&&DateTime.TryParseExact(DateTime.Now.Year+"/"+header[2],"yyyy/MMdd/HHmmss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out var at))observed-=Math.Max(0,(DateTime.Now-at).TotalSeconds);
            if(kind is "playOneTrackInPlayingList" or "checkPlayPrivilege"){
                using var json=JsonDocument.Parse(args,new JsonDocumentOptions{MaxDepth=24});var track=json.RootElement;if(track.TryGetProperty("track",out var nested))track=nested;if(!track.TryGetProperty("id",out var id)||!long.TryParse(id.ToString(),out long song)||song<=0)return;
                if(kind=="checkPlayPrivilege"&&_songId>0&&_songId!=song)return;
                if(_songId!=song){_songId=song;_position=_duration=0;_title=_artist=_album="";_ready=false;}
                if(track.TryGetProperty("name",out var title))_title=title.GetString()??"";
                if(track.TryGetProperty("artists",out var artists)&&artists.ValueKind==JsonValueKind.Array)_artist=string.Join("/",artists.EnumerateArray().Select(a=>a.TryGetProperty("name",out var name)?name.GetString():"").Where(s=>!string.IsNullOrWhiteSpace(s)));
                if(track.TryGetProperty("album",out var album)&&album.TryGetProperty("name",out var albumName))_album=albumName.GetString()??"";
                if(track.TryGetProperty("duration",out var duration)&&duration.TryGetDouble(out double ms)&&double.IsFinite(ms)&&ms>0&&ms<86400000)_duration=ms/1000;
            }else if(kind.StartsWith("native",StringComparison.Ordinal)&&kind.Contains("load完成",StringComparison.Ordinal)){
                using var json=JsonDocument.Parse(args);if(!json.RootElement.TryGetProperty("songId",out var id)||!long.TryParse(id.ToString(),out long song))return;if(_songId!=song){_songId=song;_title=_artist=_album="";_duration=0;}_position=0;_playing=true;_ready=true;_observed=observed;
            }else if(kind=="setPlayingPosition"&&_songId>0){if(!double.TryParse(args.Split(',')[0],NumberStyles.Float,CultureInfo.InvariantCulture,out double position)||!double.IsFinite(position)||position<0||position>=86400)return;_position=position;_observed=observed;_ready=true;
            }else if(kind.StartsWith("native",StringComparison.Ordinal)&&kind.EndsWith("state",StringComparison.Ordinal)&&_songId>0){if(!int.TryParse(args.Split(',')[0],out int status)||status is not (1 or 2))return;_position+=_playing?Math.Max(0,observed-_observed):0;_playing=status==1;_observed=observed;_ready=true;}
            _order=order;
        }catch(Exception ex)when(ex is JsonException or InvalidOperationException or FormatException){}
    }
    internal static bool Matches(Snapshot native,MediaState media)=>native.Title.Length>0&&string.Equals(native.Title.Trim(),media.Title.Trim(),StringComparison.OrdinalIgnoreCase);
}
