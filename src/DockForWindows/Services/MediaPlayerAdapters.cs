using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DockForWindows.Services;

internal enum MediaPlayerKind { Other,Netease,QqMusic,Spotify,AppleMusic }
internal static class MediaPlayerAdapters
{
    private static readonly object PresenceGate=new();private static long _presenceAt;private static Task<MediaState?>? _presence;
    internal static Task<MediaState?> RunningPlayer()
    {
        lock(PresenceGate){long now=Environment.TickCount64;if(_presence is not null&&now-_presenceAt<750)return _presence;_presenceAt=now;return _presence=Task.Run(()=>{
            foreach(var entry in new[]{("cloudmusic","网易云音乐"),("QQMusic","QQ 音乐"),("Spotify","Spotify"),("AppleMusic","Apple Music"),("foobar2000","foobar2000"),("MusicBee","MusicBee"),("AIMP","AIMP"),("winamp","Winamp")}){
                var processes=Process.GetProcessesByName(entry.Item1);try{if(processes.Length>0)return new MediaState(entry.Item2,LocalizedText.Get("等待播放器提供媒体信息"),false,false,false,false,null,TimeSpan.Zero,TimeSpan.Zero,false){SourceApp=entry.Item1+".exe",IsPending=true,CanDesktopLyrics=HasDesktopLyrics(entry.Item1+".exe")};}finally{foreach(var process in processes)process.Dispose();}
            }return (MediaState?)null;
        });}
    }
    internal static MediaPlayerKind Identify(string? source)
    {
        string name=Path.GetFileName(source??"").ToLowerInvariant();
        if(name is "cloudmusic" or "cloudmusic.exe"||name.StartsWith("netease.cloudmusic_",StringComparison.Ordinal))return MediaPlayerKind.Netease;
        if(name is "qqmusic" or "qqmusic.exe" or "tencent.qqmusic"||name.StartsWith("tencent.qqmusic_",StringComparison.Ordinal))return MediaPlayerKind.QqMusic;
        if(name is "spotify" or "spotify.exe"||name.StartsWith("spotifyab.spotifymusic_",StringComparison.Ordinal))return MediaPlayerKind.Spotify;
        if(name=="applemusic.exe"||name.StartsWith("appleinc.applemusicwin",StringComparison.Ordinal))return MediaPlayerKind.AppleMusic;
        return MediaPlayerKind.Other;
    }
    internal static bool HasDesktopLyrics(string source)=>Identify(source) is MediaPlayerKind.Netease or MediaPlayerKind.QqMusic;
    internal static void DesktopLyrics(string source)
    {
        var kind=Identify(source);
        string processName=kind==MediaPlayerKind.Netease?"cloudmusic":kind==MediaPlayerKind.QqMusic?"QQMusic":"";
        if(processName.Length==0)throw new InvalidOperationException(LocalizedText.Get("此播放器没有提供桌面歌词控制，请查看同步歌词。"));
        var processes=Process.GetProcessesByName(processName);try{if(processes.Length==0)throw new InvalidOperationException(LocalizedText.Get("播放器已退出。"));}finally{foreach(var process in processes)process.Dispose();}
        SystemToolService.PlayerLyrics(kind==MediaPlayerKind.Netease);
    }
    internal static bool SeekQq(TimeSpan position)
    {
        foreach(var process in Process.GetProcessesByName("QQMusic"))using(process){
            string path=NativeMethods.ProcessPath((uint)process.Id);if(!File.Exists(path))continue;
            var start=new ProcessStartInfo(path){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path)!};start.ArgumentList.Add("/seekto");start.ArgumentList.Add(Math.Max(0,Math.Round(position.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var launched=Process.Start(start);return launched is not null;
        }
        return false;
    }
}
