using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DockForWindows.Services;

internal sealed record PlayerAudioState(AudioState Audio,float Peak,string DeviceId);
internal static class PlayerAudioService
{
    internal static bool Matches(string source,string path,string aumid)
    {
        if(string.IsNullOrWhiteSpace(source))return false;
        if(source.Equals(aumid,StringComparison.OrdinalIgnoreCase))return true;
        int bang=source.IndexOf('!');if(bang>0&&aumid.StartsWith(source[..(bang+1)],StringComparison.OrdinalIgnoreCase))return true;
        string name=Path.GetFileNameWithoutExtension(path),target=Path.GetFileNameWithoutExtension(source);
        if(name.Equals(target,StringComparison.OrdinalIgnoreCase))return true;
        return MediaPlayerAdapters.Identify(source) switch{MediaPlayerKind.Netease=>name.Equals("cloudmusic",StringComparison.OrdinalIgnoreCase),MediaPlayerKind.QqMusic=>name.Equals("QQMusic",StringComparison.OrdinalIgnoreCase),_=>false};
    }
    internal static PlayerAudioState? Read(string source)
    {
        PlayerAudioState? result=null;
        Visit(source,(volume,meter,device)=>{
            volume.GetMasterVolume(out float level);volume.GetMute(out bool muted);float peak=0;if(meter is not null)meter.GetPeakValue(out peak);
            var value=new PlayerAudioState(new AudioState(level*100,muted),peak,device);
            if(result is null||value.Peak>result.Peak)result=value;
        });return result;
    }
    internal static void SetVolume(string source,double percent)
    {
        if(!double.IsFinite(percent))throw new ArgumentOutOfRangeException(nameof(percent));
        int count=Visit(source,(volume,_,_)=>{var context=Guid.Empty;volume.SetMasterVolume((float)Math.Clamp(percent/100,0,1),ref context);});
        if(count==0)throw new InvalidOperationException(LocalizedText.Get("播放器没有可控制的音频会话；请先在播放器中播放音频。"));
    }
    private static int Visit(string source,Action<AudioNative.ISimpleVolume,AudioNative.IMeter?,string> action)=>CoreAudio.Use(enumerator=>{
        AudioNative.IDeviceCollection? devices=null;int matched=0;var identities=new Dictionary<uint,(string Path,string Aumid)>();
        try{
            ((AudioNative.IDevices)enumerator).EnumAudioEndpoints(0,1,out devices);devices.GetCount(out uint total);
            for(uint d=0;d<Math.Min(total,128);d++){
                AudioNative.IDevice? device=null;object? manager=null;AudioNative.ISessions? sessions=null;
                try{
                    devices.Item(d,out device);device.GetId(out string id);var iid=typeof(AudioNative.ISessionManager).GUID;device.Activate(ref iid,23,0,out manager);((AudioNative.ISessionManager)manager).GetSessionEnumerator(out sessions);sessions.GetCount(out int count);
                    for(int i=0;i<Math.Min(count,1024);i++){
                        object? session=null;
                        try{
                            sessions.GetSession(i,out session);var control=(AudioNative.ISession)session;control.GetState(out int state);if(state==2||control.IsSystemSoundsSession()==0)continue;control.GetProcessId(out uint pid);if(pid==0)continue;
                            if(!identities.TryGetValue(pid,out var identity)){identity=(NativeMethods.ProcessPath(pid),AppId(pid));identities[pid]=identity;}
                            if(!Matches(source,identity.Path,identity.Aumid))continue;
                            AudioNative.IMeter? meter=null;try{meter=(AudioNative.IMeter)session;}catch(InvalidCastException){}
                            action((AudioNative.ISimpleVolume)session,meter,id);matched++;
                        }catch(COMException){}finally{AudioNative.Release(session);}
                    }
                }catch(COMException){}finally{AudioNative.Release(sessions);AudioNative.Release(manager);AudioNative.Release(device);}
            }
            return matched;
        }finally{AudioNative.Release(devices);}
    });
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern int GetApplicationUserModelId(nint process,ref uint length,StringBuilder? name);
    private static string AppId(uint pid)
    {
        nint handle=NativeMethods.OpenProcess(0x1000,false,pid);if(handle==0)return "";
        try{uint length=0;if(GetApplicationUserModelId(handle,ref length,null)!=122||length>1024)return "";var text=new StringBuilder((int)length);return GetApplicationUserModelId(handle,ref length,text)==0?text.ToString():"";}finally{NativeMethods.CloseHandle(handle);}
    }
}

internal static class AudioNative
{
    internal static void Release(object? value){if(value is not null&&Marshal.IsComObject(value))Marshal.FinalReleaseComObject(value);}
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface IDevices
    {
        void EnumAudioEndpoints(int flow,uint mask,out IDeviceCollection devices);void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IDevice device);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface IDeviceCollection{void GetCount(out uint count);void Item(uint index,out IDevice device);}
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface IDevice
    {
        void Activate(ref Guid iid,uint context,nint parameters,[MarshalAs(UnmanagedType.IUnknown)]out object value);void OpenPropertyStore(uint access,out nint store);void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);void GetState(out uint state);
    }
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface ISessionManager
    {
        void GetAudioSessionControl(nint guid,uint flags,out nint control);void GetSimpleAudioVolume(nint guid,uint flags,out nint volume);void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface ISessions{void GetCount(out int count);void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)]out object session);}
    [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface ISession
    {
        void GetState(out int state);void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)]out string name);void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)]string name,ref Guid context);void GetIconPath([MarshalAs(UnmanagedType.LPWStr)]out string path);void SetIconPath([MarshalAs(UnmanagedType.LPWStr)]string path,ref Guid context);void GetGroupingParam(out Guid group);void SetGroupingParam(ref Guid group,ref Guid context);void RegisterAudioSessionNotification(nint callback);void UnregisterAudioSessionNotification(nint callback);
        void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)]out string id);void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)]out string id);void GetProcessId(out uint id);[PreserveSig]int IsSystemSoundsSession();void SetDuckingPreference([MarshalAs(UnmanagedType.Bool)]bool ignore);
    }
    [ComImport,Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface ISimpleVolume
    {void SetMasterVolume(float value,ref Guid context);void GetMasterVolume(out float value);void SetMute([MarshalAs(UnmanagedType.Bool)]bool value,ref Guid context);void GetMute([MarshalAs(UnmanagedType.Bool)]out bool value);}
    [ComImport,Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface IMeter
    {void GetPeakValue(out float value);void GetMeteringChannelCount(out uint count);void GetChannelsPeakValues(uint count,[Out,MarshalAs(UnmanagedType.LPArray,SizeParamIndex=0)]float[] peaks);void QueryHardwareSupport(out uint mask);}
    [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface IAudioClient
    {
        void Initialize(int mode,uint flags,long duration,long period,nint format,ref Guid session);void GetBufferSize(out uint frames);void GetStreamLatency(out long latency);void GetCurrentPadding(out uint frames);[PreserveSig]int IsFormatSupported(int mode,nint format,out nint closest);void GetMixFormat(out nint format);void GetDevicePeriod(out long normal,out long minimum);void Start();void Stop();void Reset();void SetEventHandle(nint handle);void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
    }
    [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]internal interface ICaptureClient
    {[PreserveSig]int GetBuffer(out nint data,out uint frames,out uint flags,out ulong position,out ulong clock);void ReleaseBuffer(uint frames);void GetNextPacketSize(out uint frames);}
}
