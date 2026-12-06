using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DockForWindows.Services;
using DockForWindows.Views;
using DockForWindows.Models;
using DockForWindows.ViewModels;
using MediaState=DockForWindows.Services.MediaState;

internal static class DockMusicChecks
{
    internal static int Center(string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;
        app.Startup+=async(_,_)=>{Window? window=null;DockMusicPlayer? player=null;try{
            var phased=new MusicHalo();var maxima=new double[4];var peakTimes=new double[4];for(int i=0;i<12;i++){phased.UpdatePulse(i==0?1:0,.05);for(int edge=0;edge<4;edge++){double level=phased.EdgeLevels[edge];Check(level>=.18,"each edge keeps its base glow");if(level>maxima[edge]){maxima[edge]=level;peakTimes[edge]=(i+1)*.05;}}}for(int edge=0;edge<4;edge++)Check(Math.Abs(peakTimes[edge]-peakTimes[0]-edge*.1)<.001,"real beat reaches successive edges with 100ms phase offsets");
            player=new DockMusicPlayer(_=>Task.CompletedTask,_=>{},()=>{},_=>{});window=new Window{Width=400,Height=400,Content=player,ShowInTaskbar=false,Background=Brushes.DimGray};
            var state=new MediaState("Center check","",false,true,true,true,null,TimeSpan.Zero,TimeSpan.FromSeconds(100),true);player.Configure(50,false,false);player.Update(state);window.Show();
            foreach(double size in new[]{32d,50d,64d})foreach(bool vertical in new[]{false,true}){
                player.Configure(size,vertical,false);player.SetHovered(true);await Task.Delay(80);window.UpdateLayout();var card=Field<Grid>(player,"_card");var controls=Field<StackPanel>(player,"_controls");
                foreach(var button in controls.Children.OfType<Button>()){var icon=(FrameworkElement)button.Content;var center=icon.TransformToVisual(card).Transform(new Point(icon.ActualWidth/2,icon.ActualHeight/2));Console.WriteLine($"size={size} vertical={vertical} icon centerY={center.Y:F3} card centerY={card.ActualHeight/2:F3}");Check(Math.Abs(center.Y-card.ActualHeight/2)<.01,"each icon is vertically centered in the whole player");}
                var middle=controls.Children.OfType<Button>().ElementAt(1);var point=middle.TransformToVisual(card).Transform(new Point(middle.ActualWidth/2,middle.ActualHeight/2));Check(Math.Abs(point.X-card.ActualWidth/2)<.01,"play icon is horizontally centered");
                Check(player.GetType().GetField("_seek",BindingFlags.Instance|BindingFlags.NonPublic) is null,"Dock player has no progress slider or obsolete hot area");
                if(size==50&&!vertical){Capture(window,Path.Combine(output,"centered.png"));var wave=Field<MusicWaveView>(player,"_wave");wave.SetLevels(Enumerable.Range(0,21).Select(i=>(float)(.3+.5*Math.Abs(Math.Sin(i)))).ToArray());Check(Field<float[]>(wave,"_levels").Length==17,"waveform draws 17 bars from the actual sampled spectrum");
                    player.UpdateGlow(.2,.8,1d/60);Check(player.LightAmount<.35,"fresh attack rises gradually instead of snapping bright");for(int i=0;i<20;i++)player.UpdateGlow(.2,.8,1d/60);var halo=Field<MusicHalo>(player,"_halo");Check(player.LightAmount>.45&&halo.Opacity>.5&&ReferenceEquals(halo.Data,card.Clip),"audio-energy pulse brightens soft halo along the shared outline");player.SetHovered(false);await Task.Delay(80);Capture(window,Path.Combine(output,"thicker-wave-glow.png"));
                    for(int i=0;i<360;i++)player.UpdateGlow(.08,.3,1d/60);double sustained=player.LightAmount;for(int i=0;i<45;i++)player.UpdateGlow(.35,.9,1d/60);Check(player.LightAmount>sustained*3,"a fresh musical attack is visibly brighter than sustained energy");var emission=MusicArtwork.Emission(Color.FromRgb(30,96,116));Check(Math.Max(emission.R,Math.Max(emission.G,emission.B))==255&&emission.B-emission.R>150,"edge emission increases brightness without whitening the album hue");
                    for(int i=0;i<180;i++)player.UpdateGlow(0,0,1d/60);Check(player.LightAmount>=.18&&player.LightAmount<.181,"playing silence settles at the visible base glow");player.UpdateGlow(.4,1,.05);player.SetHostActive(false);Check(player.LightAmount==0,"hidden player releases its pulse immediately");player.SetHostActive(true);
                }
            }result=0;
        }catch(Exception ex){Console.WriteLine(ex);}finally{player?.Dispose();window?.Close();app.Shutdown();}};app.Run();return result;
    }
    internal static int Inspect(string output){var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;app.Startup+=async(_,_)=>{try{using var media=new MediaControlService();await media.Initialize();var state=await media.Read();var audio=await media.ReadPlayerVolume();var foundLyrics=state is null?null:await MediaLyricsService.Get(state);string json=System.Text.Json.JsonSerializer.Serialize(new{Media=state is null?null:state with{Artwork=null},Audio=audio,Native=await NeteasePlaybackReader.Read(),LyricsLookup=foundLyrics is null?null:new{foundLyrics.Source,Count=foundLyrics.Lines.Count,foundLyrics.Error}},new System.Text.Json.JsonSerializerOptions{WriteIndented=true});File.WriteAllText(output,json);Console.WriteLine(json);result=0;}catch(Exception ex){Console.WriteLine(ex);}finally{app.Shutdown();}};app.Run();return result;}
    private static int _checks;
    private static void Check(bool value,string message){if(!value)throw new Exception(message);_checks++;Console.WriteLine("PASS "+message);}
    private static T Field<T>(object owner,string name)=>(T)owner.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(owner)!;
    private static System.Collections.Generic.IEnumerable<T> Children<T>(DependencyObject root)where T:DependencyObject{if(root is T found)yield return found;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Children<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
    internal static int Run(string output)
    {
        Directory.CreateDirectory(output);var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;
        app.Startup+=async(_,_)=>{
            Window? window=null;DockMusicPlayer? player=null;
            try{
                Check(MediaPlayerAdapters.Identify("cloudmusic.exe")==MediaPlayerKind.Netease,"NetEase profile");
                Check(MediaPlayerAdapters.Identify("QQMusic.exe")==MediaPlayerKind.QqMusic,"QQ profile");
                Check(MediaPlayerAdapters.Identify("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")==MediaPlayerKind.Spotify,"packaged Spotify profile");
                Check(MediaPlayerAdapters.Identify("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App")==MediaPlayerKind.AppleMusic,"packaged Apple profile");
                Check(MediaPlayerAdapters.Identify("SpotifyFake.exe")==MediaPlayerKind.Other,"unknown app retains generic capabilities");
                Check(PlayerAudioService.Matches("Spotify.exe","C:/apps/Spotify.exe","")&&!PlayerAudioService.Matches("Spotify.exe","C:/apps/Other.exe",""),"audio volume excludes unrelated apps");
                Check(PlayerAudioService.Matches("AppleInc.AppleMusicWin_x!App","C:/AppleMusicLibrary.exe","AppleInc.AppleMusicWin_x!Library"),"packaged companion audio session");
                var lyrics=MediaLyricsService.Parse("[00:02.50]later\n[00:01.00][00:03.00]repeat\n[00:99.00]invalid",null,false);
                Check(lyrics.Lines.Count==3&&lyrics.LineAt(TimeSpan.FromSeconds(2.6))=="later"&&lyrics.LineAt(TimeSpan.FromSeconds(.5))=="","timestamp parsing and lyric synchronization");
                Check(MediaLyricsService.Parse(null,"plain lyric",false).Plain=="plain lyric","plain lyrics survive absent timestamps");
                Check(MediaControlService.PositionAt(TimeSpan.FromSeconds(8),TimeSpan.FromSeconds(10),true,2,3)==TimeSpan.FromSeconds(10),"timeline clamps at duration");
                var buffer=new AudioWaveformBuffer();var bands=new float[32];buffer.Copy(bands);Check(bands.All(x=>x==0),"silence has no synthetic waveform");
                for(int i=0;i<2048;i++)buffer.Push((float)(.5*Math.Sin(i*.2)));buffer.Copy(bands);float energy=bands.Max();buffer.Copy(bands,.25f);Check(energy>.3&&bands.Max()<energy*.26,"waveform follows real sample energy and gain");
                var spectrum=new float[21];for(int i=0;i<2048;i++)buffer.Push((float)(.5*Math.Sin(i*2*Math.PI*440/48000)));buffer.Copy(spectrum);int low=Array.IndexOf(spectrum,spectrum.Max());Check(spectrum.Count(x=>x>spectrum.Max()*.2)<6,"a tone lights a few real frequency bands instead of a uniform barcode");
                for(int i=0;i<2048;i++)buffer.Push((float)(.5*Math.Sin(i*2*Math.PI*4000/48000)));buffer.Copy(spectrum);Check(Array.IndexOf(spectrum,spectrum.Max())>low,"frequency bands follow pitch rather than synthetic motion");
                for(int i=0;i<2048;i++)buffer.Push(float.NaN);buffer.Copy(bands);Check(bands.All(x=>x==0),"non-finite audio is sanitized");
                byte[] pixels=Enumerable.Range(0,80*40).SelectMany(_=>new byte[]{0,0,240,255}).ToArray();var bitmap=BitmapSource.Create(80,40,96,96,PixelFormats.Bgra32,null,pixels,80*4);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=new MemoryStream();encoder.Save(stream);var art=stream.ToArray();var palette=MusicArtwork.Decode(art);
                Check(palette.Image!.PixelWidth==128&&palette.Image.PixelHeight==64&&palette.Colors[0].R>230&&palette.Colors[0].G<10,"album decode preserves aspect and extracts actual color");
                var state=new MediaState(" ","",false,true,true,true,art,TimeSpan.FromSeconds(3),TimeSpan.FromSeconds(30),true){SourceApp="fixture.exe"};
                player=new DockMusicPlayer(_=>Task.CompletedTask,_=>{},()=>{},_=>{});player.Configure(50,false,false);player.Update(state);
                window=new Window{Width=440,Height=180,Content=player,Background=Brushes.DimGray,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterScreen};window.Show();await Task.Delay(250);window.UpdateLayout();
                Check(player.OpenProgress==1&&player.LayoutLength==player.FullLength,"player expands to exact reserved span");
                var card=Field<Grid>(player,"_card");Check(Math.Abs(player.FullLength-202*.66)<.001&&card.Height==58,"requested shorter and taller proportions");Check(card.Clip.ToString()==DockSurface.CreateGeometry(new Size(card.Width,card.Height),80).ToString(),"player uses the exact shared Dock corner equation");
                var ambience=Field<MusicAmbience>(player,"_ambience");var material=Field<SolidColorBrush>(ambience,"_base");Check(material.Color.R==0&&material.Color.G==0&&material.Color.B==0&&material.Color.A==96,"base is transparent black, not an opaque album-color plate");
                var controls=Field<StackPanel>(player,"_controls");var wave=Field<MusicWaveView>(player,"_wave");player.SetHovered(true);window.UpdateLayout();
                Check(controls.Opacity==1&&wave.Opacity==0&&controls.Children.Count==3,"hover replaces waveform with three transport controls");
                var glass=Children<GlassButtonChrome>(controls).ToArray();Check(glass.Length==0&&controls.Children.OfType<Button>().All(x=>x.Width<=24),"transport is smaller plain icons without glass chrome");
                Check(Field<Brush>(wave,"_ink") is LinearGradientBrush gradient&&gradient.GradientStops.Count==3,"waveform uses three album-derived gradient stops");
                var play=Field<Button>(player,"_play");play.Focus();player.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=System.Windows.Input.Mouse.MouseLeaveEvent});Check(controls.Opacity==0&&wave.Opacity==1,"mouse leave restores waveform despite click-retained keyboard focus");player.Update(state with{Playing=false});player.SetHovered(true);player.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0){RoutedEvent=System.Windows.Input.Mouse.MouseLeaveEvent});Check(controls.Opacity==0&&wave.Opacity==1,"pause then mouse leave restores waveform");player.SetHovered(true);
                Check(player.GetType().GetField("_seek",BindingFlags.Instance|BindingFlags.NonPublic) is null,"Dock player has no progress slider or obsolete hot area");
                await Task.Delay(150);Capture(window,Path.Combine(output,"hover.png"));player.SetHovered(false);wave.SetLevels(Enumerable.Range(0,21).Select(i=>(float)(.25+.65*Math.Abs(Math.Sin(i*1.7)))).ToArray());await Task.Delay(150);Capture(window,Path.Combine(output,"wave.png"));
                window.Height=360;player.Configure(50,true,false);window.UpdateLayout();await Task.Delay(150);Capture(window,Path.Combine(output,"vertical.png"));Check(player.DesiredSize.Height==player.FullLength,"side Dock rotates the player without changing its proportion");
                player.Configure(50,false,true);player.Update(null);await Task.Delay(60);double midway=player.OpenProgress;Check(midway>0&&midway<1,"closing retains animated intermediate frames");player.Update(state);await Task.Delay(550);Check(player.OpenProgress>.999,"close can reverse immediately");player.Update(null);await Task.Delay(550);Check(player.OpenProgress<.001&&!player.Allocated,"close collapses fully and releases slot");
                await Integration(output,state);await NativeAudio(output);
                Console.WriteLine($"{_checks} music checks passed");result=0;
            }catch(Exception ex){Console.WriteLine(ex);}finally{player?.Dispose();window?.Close();app.Shutdown();}
        };app.Run();return result;
    }
    private static void Capture(Window window,string path){window.UpdateLayout();var image=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(window);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(path))png.Save(file);var point=window.PointToScreen(new Point());var dpi=VisualTreeHelper.GetDpi(window);using var screen=new System.Drawing.Bitmap((int)(window.ActualWidth*dpi.DpiScaleX),(int)(window.ActualHeight*dpi.DpiScaleY));using(var graphics=System.Drawing.Graphics.FromImage(screen))graphics.CopyFromScreen((int)point.X,(int)point.Y,0,0,screen.Size);screen.Save(Path.ChangeExtension(path,"screen.png"),System.Drawing.Imaging.ImageFormat.Png);}
    private static async Task Integration(string output,MediaState state)
    {
        using var icons=new IconService();var settings=new DockSettings{Theme=DockTheme.Glass,Animations=false,AutoHide=false,HideWhenFullscreen=false,HideOnDesktop=false,ShowRunningApps=false,ShowRecentApps=false};
        var model=new DockViewModel(settings,new SettingsService(Path.Combine(output,"isolated-data")),icons);using var tracker=new WindowTracker(Application.Current.Dispatcher);var dock=new DockWindow(model,tracker);
        try{
            dock.Show();await Task.Delay(200);var timer=Field<System.Windows.Threading.DispatcherTimer>(dock,"_musicPoll");timer.Stop();
            foreach(var edge in new[]{DockEdge.Bottom,DockEdge.Left,DockEdge.Right}){
                settings.Edge=edge;typeof(DockWindow).GetField("_dockMusicState",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(dock,state);
                typeof(DockWindow).GetMethod("Rebuild",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(dock,null);dock.PositionDock();await Task.Delay(180);dock.UpdateLayout();
                var strip=Field<DockStrip>(dock,"_strip");var player=Field<DockMusicPlayer>(dock,"_dockMusic");int index=strip.Children.IndexOf(player);int recycle=strip.Children.Cast<UIElement>().Select((x,i)=>(x,i)).Where(x=>x.x is DockTile tile&&tile.Item.Pin.Kind==ItemKind.RecycleBin).Select(x=>x.i).FirstOrDefault(-1);
                Check(index>=0&&recycle==index+1,$"{edge}: music sits immediately before Recycle Bin");
                Check(Math.Abs(DockStrip.GetMainLength(player)-player.FullLength)<.01,$"{edge}: strip reserves the full player span");
                var card=Field<Grid>(player,"_card");var surface=Field<DockSurface>(dock,"_surface");var visualBounds=card.TransformToVisual(dock).TransformBounds(new Rect(card.RenderSize));var plateBounds=surface.TransformToVisual(dock).TransformBounds(new Rect(surface.RenderSize));Check(edge==DockEdge.Bottom?Math.Abs(visualBounds.Top+visualBounds.Height/2-plateBounds.Top-plateBounds.Height/2)<.5:Math.Abs(visualBounds.Left+visualBounds.Width/2-plateBounds.Left-plateBounds.Width/2)<.5,$"{edge}: player is centered across the Dock plate");Capture(dock,Path.Combine(output,"dock-"+edge+".png"));
                for(int i=0;i<20;i++)player.UpdateGlow(.2,.8,1d/60);Check(Field<double>(surface,"_musicLightAmount")>.45&&Field<Rect>(surface,"_musicLightBounds")==player.LightBounds(surface),$"{edge}: glass light follows the same pulse and actual player coordinates");await Task.Delay(80);Capture(dock,Path.Combine(output,"glow-"+edge+".png"));player.SetHostActive(false);Check(Field<double>(surface,"_musicLightAmount")==0,$"{edge}: glass light clears with hidden player");player.SetHostActive(true);
            }
            foreach(string name in new[]{"_edgeTimer","_hideDelay"})Field<System.Windows.Threading.DispatcherTimer>(dock,name).Stop();
            var fullscreenPlayer=Field<DockMusicPlayer>(dock,"_dockMusic");fullscreenPlayer.Configure(settings.IconSize,true,true);typeof(DockWindow).GetField("_fullscreenActive",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(dock,true);typeof(DockWindow).GetMethod("SetHidden",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(dock,new object[]{true});fullscreenPlayer.Update(state with{Playing=true});dock.Reveal();Check(Field<bool>(fullscreenPlayer,"_hostActive")&&Field<bool>(fullscreenPlayer,"_rendering"),"fullscreen edge reveal restarts audio sampling and rendering");
            await (Task)typeof(DockWindow).GetMethod("ReadDockMusic",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(dock,null)!;Check(Field<bool>(fullscreenPlayer,"_hostActive"),"media refresh cannot freeze a revealed fullscreen player");dock.PositionDock();Check(!Field<bool>(dock,"_hidden")&&Field<bool>(fullscreenPlayer,"_hostActive"),"fullscreen relayout preserves the visible player's active state");typeof(DockWindow).GetField("_fullscreenActive",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(dock,false);dock.Reveal();Check(Field<bool>(fullscreenPlayer,"_hostActive"),"normal or split-window reveal keeps sampling enabled");typeof(DockWindow).GetField("_dockMusicState",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(dock,state);fullscreenPlayer.Update(state);
            var orb=Field<Window>(dock,"_drawerOrb");nint dockHandle=new System.Windows.Interop.WindowInteropHelper(dock).Handle,orbHandle=new System.Windows.Interop.WindowInteropHelper(orb).Handle;
            var blocker=new Window{Width=100,Height=100,Left=100,Top=100,Topmost=true,ShowActivated=false,ShowInTaskbar=false};try{blocker.Show();await Task.Delay(100);nint blockerHandle=new System.Windows.Interop.WindowInteropHelper(blocker).Handle;NativeMethods.SetWindowPos(blockerHandle,orbHandle,0,0,0,0,0x213);typeof(DockWindow).GetMethod("PositionDesktopDrawerOrb",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(dock,null);Check(NativeMethods.GetWindow(dockHandle,3)==orbHandle,"orb and Dock remain adjacent when another topmost window interleaves them");}finally{blocker.Close();}
            typeof(DockWindow).GetField("_musicDisposed",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(dock,true);
            var currentPlayer=Field<DockMusicPlayer>(dock,"_dockMusic");var currentSurface=Field<DockSurface>(dock,"_surface");for(int i=0;i<20;i++)currentPlayer.UpdateGlow(.2,.8,1d/60);
            Field<DockStrip>(dock,"_strip").Children.Clear();Check(Field<double>(currentSurface,"_musicLightAmount")==0,"detaching a glowing player clears spill without transforming disconnected visuals");
            for(int rebuild=0;rebuild<12;rebuild++){typeof(DockWindow).GetMethod("Rebuild",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(dock,null);currentPlayer.UpdateGlow(.3,.9,.05);}
            await Task.Delay(180);Check(currentPlayer.FindCommonVisualAncestor(currentSurface) is not null,"repeated real Dock rebuilds reattach a glowing player without UI exceptions");
        }finally{dock.Close();}
        var center=new ControlCenterWindow(settings);try{
            typeof(ControlCenterWindow).GetField("_mediaState",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(center,state with{Lyrics=MediaLyricsService.Parse("[00:01]line",null,false)});
            center.Show();center.OpenMedia();await Task.Delay(350);center.UpdateLayout();Check(Children<MediaLyricsView>(center).Any(),"Control Center detail includes shared synchronized lyrics");
            Capture(center,Path.Combine(output,"control-center.png"));
        }finally{center.Close();}
    }
    private static async Task NativeAudio(string output)
    {
        string path=Path.Combine(output,"quiet-signal.wav");using(var file=File.Create(path))using(var writer=new BinaryWriter(file)){int n=48000*3;writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+n*2);writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(48000);writer.Write(96000);writer.Write((short)2);writer.Write((short)16);writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(n*2);for(int i=0;i<n;i++)writer.Write((short)(900*Math.Sin(i*2*Math.PI*440/48000)));}
        using var media=new Windows.Media.Playback.MediaPlayer();media.CommandManager.IsEnabled=false;media.Volume=.05;media.IsLoopingEnabled=true;media.Source=Windows.Media.Core.MediaSource.CreateFromUri(new Uri(path));media.Play();
        string source=Path.GetFileName(Environment.ProcessPath)!;PlayerAudioState? original=null;
        try{
            for(int i=0;i<30&&original is null;i++){await Task.Delay(100);original=await Task.Run(()=>PlayerAudioService.Read(source));}
            Check(original is not null,"native CoreAudio discovers actual test audio session");
            double target=Math.Clamp(original!.Audio.Volume-3,0,100);await Task.Run(()=>PlayerAudioService.SetVolume(source,target));var changed=await Task.Run(()=>PlayerAudioService.Read(source));Check(Math.Abs(changed!.Audio.Volume-target)<.2,"per-app volume writes and reads real audio session");
            await Task.Run(()=>PlayerAudioService.SetVolume(source,original.Audio.Volume));
            using var capture=new MusicAudioWaveform();capture.SetSource(source);var levels=new float[32];double peak=0;for(int i=0;i<30;i++){await Task.Delay(100);capture.CopyTo(levels);peak=Math.Max(peak,levels.Max());}
            Check(peak>0&&capture.Error is null,"WASAPI loopback yields genuine samples without COM errors");media.Pause();capture.SetSource(null);await Task.Delay(100);capture.CopyTo(levels);Check(levels.Max()<.00001,"stopping capture on pause immediately clears waveform");
        }finally{media.Pause();if(original is not null)await Task.Run(()=>PlayerAudioService.SetVolume(source,original.Audio.Volume));media.Source=null;}
    }
}
