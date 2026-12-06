using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DockForWindows.Services;

internal sealed class AudioWaveformBuffer
{
    private readonly float[] _samples=new float[2048];private readonly double[] _real=new double[2048],_imaginary=new double[2048],_window=new double[2048];private int _cursor,_count;
    internal AudioWaveformBuffer(){for(int i=0;i<_window.Length;i++)_window[i]=.5-.5*Math.Cos(2*Math.PI*i/(_window.Length-1));}
    internal void Push(float value){_samples[_cursor]=float.IsFinite(value)?Math.Clamp(value,-1,1):0;_cursor=(_cursor+1)%_samples.Length;_count=Math.Min(_samples.Length,_count+1);}
    internal void Copy(Span<float> values,float gain=1,int sampleRate=48000)
    {
        int n=_samples.Length;Array.Clear(_imaginary);
        for(int i=0;i<n;i++)_real[i]=(i<n-_count?0:_samples[(_cursor+i)%n])*_window[i];
        for(int i=1,j=0;i<n;i++){int bit=n>>1;for(;(j&bit)!=0;bit>>=1)j^=bit;j^=bit;if(i<j)(_real[i],_real[j])=(_real[j],_real[i]);}
        for(int length=2;length<=n;length<<=1){double angle=-2*Math.PI/length,cos=Math.Cos(angle),sin=Math.Sin(angle);for(int start=0;start<n;start+=length){double wr=1,wi=0;for(int j=0;j<length/2;j++){int a=start+j,b=a+length/2;double re=_real[b]*wr-_imaginary[b]*wi,im=_real[b]*wi+_imaginary[b]*wr;_real[b]=_real[a]-re;_imaginary[b]=_imaginary[a]-im;_real[a]+=re;_imaginary[a]+=im;double next=wr*cos-wi*sin;wi=wr*sin+wi*cos;wr=next;}}}
        double high=Math.Min(12000,sampleRate*.45);
        for(int band=0;band<values.Length;band++){int start=Math.Max(1,(int)Math.Floor(45*Math.Pow(high/45,band/(double)values.Length)*n/sampleRate)),end=Math.Min(n/2,(int)Math.Ceiling(45*Math.Pow(high/45,(band+1d)/values.Length)*n/sampleRate));double peak=0;for(int i=start;i<end;i++)peak=Math.Max(peak,_real[i]*_real[i]+_imaginary[i]*_imaginary[i]);values[band]=(float)Math.Clamp(Math.Sqrt(peak)*4/n*gain,0,1);}
    }
}
internal sealed class MusicAudioWaveform : IDisposable
{
    private readonly object _gate=new();private readonly float[] _bands=new float[21];private readonly Thread _thread;private string _source="",_frameSource="";private string? _error;private volatile bool _stopping;private long _sampleTick;
    internal string? Error=>Volatile.Read(ref _error);
    internal MusicAudioWaveform(){_thread=new Thread(Run){IsBackground=true,Name="Dock music audio"};_thread.SetApartmentState(ApartmentState.MTA);_thread.Start();}
    internal void SetSource(string? source)=>Volatile.Write(ref _source,source??"");
    internal void CopyTo(Span<float> destination){lock(_gate){if(_frameSource!=Volatile.Read(ref _source)||ControlTime()-_sampleTick/(double)Stopwatch.Frequency>.2)destination.Clear();else _bands.AsSpan(0,Math.Min(destination.Length,_bands.Length)).CopyTo(destination);}}
    private void Clear(){lock(_gate)Array.Clear(_bands);}
    private void Run()
    {
        while(!_stopping){string source=Volatile.Read(ref _source);if(source.Length==0){Clear();Thread.Sleep(50);continue;}
            try{var player=PlayerAudioService.Read(source);if(player is null){Clear();Volatile.Write(ref _error,LocalizedText.Get("播放器尚未建立音频输出会话。"));Thread.Sleep(200);continue;}Capture(source,player);}catch(Exception ex){Clear();Volatile.Write(ref _error,ex.Message);for(int i=0;i<20&&!_stopping;i++)Thread.Sleep(25);}
        }Clear();
    }
    private void Capture(string source,PlayerAudioState player)
    {
        object? clientObject=null,captureObject=null;nint format=0;AudioNative.IAudioClient? client=null;
        try{
            clientObject=CoreAudio.Use(enumerator=>{AudioNative.IDevice? device=null;try{((AudioNative.IDevices)enumerator).GetDevice(player.DeviceId,out device);var iid=typeof(AudioNative.IAudioClient).GUID;device.Activate(ref iid,23,0,out var value);return value;}finally{AudioNative.Release(device);}});
            client=(AudioNative.IAudioClient)clientObject;client.GetMixFormat(out format);int channels=(ushort)Marshal.ReadInt16(format,2),block=(ushort)Marshal.ReadInt16(format,12),bits=(ushort)Marshal.ReadInt16(format,14),tag=(ushort)Marshal.ReadInt16(format);
            if(tag==0xfffe){var subtype=Marshal.PtrToStructure<Guid>(format+24);tag=subtype==new Guid("00000003-0000-0010-8000-00AA00389B71")?3:subtype==new Guid("00000001-0000-0010-8000-00AA00389B71")?1:0;}
            if(channels<1||channels>32||block<channels*(bits/8)||!((tag==3&&bits==32)||(tag==1&&bits is 16 or 24 or 32)))throw new NotSupportedException(LocalizedText.Get("当前音频输出格式暂不支持波形分析。"));
            var session=Guid.Empty;client.Initialize(0,0x20000,1_000_000,0,format,ref session);var captureId=typeof(AudioNative.ICaptureClient).GUID;client.GetService(ref captureId,out captureObject);var capture=(AudioNative.ICaptureClient)captureObject;client.Start();Volatile.Write(ref _error,null);
            var samples=new AudioWaveformBuffer();var levels=new float[21];byte[] buffer=Array.Empty<byte>();double lastPacket=ControlTime(),nextRead=0;int sampleRate=Marshal.ReadInt32(format,4);
            while(!_stopping&&Volatile.Read(ref _source)==source){
                double now=ControlTime();if(now>=nextRead){var updated=PlayerAudioService.Read(source);if(updated is null||updated.DeviceId!=player.DeviceId)break;player=updated;nextRead=now+.1;}
                capture.GetNextPacketSize(out uint count);
                while(count>0&&!_stopping){int hr=capture.GetBuffer(out nint data,out uint frames,out uint flags,out _,out _);Marshal.ThrowExceptionForHR(hr);if(hr!=0)break;
                    try{int bytes=checked((int)frames*block);if(bytes>8*1024*1024)throw new InvalidOperationException("Unexpected audio packet size.");if(buffer.Length<bytes)buffer=new byte[bytes];bool silent=(flags&2)!=0||data==0||player.Audio.Muted||player.Peak<.000001;
                        if(!silent)Marshal.Copy(data,buffer,0,bytes);
                        for(int f=0;f<frames;f++){float mono=0;if(!silent)for(int c=0;c<channels;c++){int p=f*block+c*(bits/8);mono+=tag==3?BitConverter.ToSingle(buffer,p):bits==16?BitConverter.ToInt16(buffer,p)/32768f:bits==32?BitConverter.ToInt32(buffer,p)/2147483648f:((buffer[p]|buffer[p+1]<<8|buffer[p+2]<<16)<<8>>8)/8388608f;}samples.Push(mono/channels);}
                        lastPacket=now;
                    }finally{capture.ReleaseBuffer(frames);}capture.GetNextPacketSize(out count);
                }
                samples.Copy(levels,sampleRate:sampleRate);lock(_gate){_frameSource=source;if(now-lastPacket>.15)Array.Clear(_bands);else {levels.CopyTo(_bands,0);_sampleTick=(long)(lastPacket*Stopwatch.Frequency);}}Thread.Sleep(10);
            }
        }finally{try{client?.Stop();}catch(COMException){}if(format!=0)Marshal.FreeCoTaskMem(format);AudioNative.Release(captureObject);AudioNative.Release(clientObject);Clear();}
    }
    private static double ControlTime()=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    public void Dispose(){_stopping=true;Volatile.Write(ref _source,"");Clear();}
}
