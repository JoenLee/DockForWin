using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using DockForWindows.Services;

internal static class TaskbarAccessoryChecks
{
    [STAThread]
    internal static int Run()
    {
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        int result=1;
        app.Startup+=async (_,_)=>
        {
            Window? entry=null;
            var originalAnchor=ControlCenterEntryService.NetworkAnchor;
            try
            {
                // Explorer can be collapsed while this isolated test starts.
                ControlCenterEntryService.NetworkAnchor=new Rect(200,200,100,40);
                var type=typeof(ControlCenterEntryService).Assembly.GetType("DockForWindows.Services.ControlCenterTaskbarEntry")!;
                entry=(Window)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{(Action)(()=>{})},null)!;
                entry.Show();await Task.Delay(200);
                var before=ControlCenterEntryService.AccessoryBounds;
                if(before.IsEmpty||!entry.IsVisible)throw new Exception("Tray accessory has no visible native fallback position.");
                type.GetMethod("Place",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(entry,new object[]{Rect.Empty});
                if(ControlCenterEntryService.AccessoryBounds!=before||!entry.IsVisible)throw new Exception("A missing scan hid the tray accessory.");
                foreach(double height in new[]{0d,1d,4d})
                    type.GetMethod("Place",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(entry,new object[]{new Rect(200,200,100,height)});
                if(ControlCenterEntryService.AccessoryBounds!=before)throw new Exception("A collapsed taskbar replaced the last valid accessory position.");
                Console.WriteLine("PASS tray accessory retains its valid position through missing and collapsed taskbar anchors without negative dimensions");result=0;
            }
            catch(Exception error){Console.Error.WriteLine(error);}
            finally{(entry as IDisposable)?.Dispose();ControlCenterEntryService.NetworkAnchor=originalAnchor;app.Shutdown(result);}
        };
        app.Run();return result;
    }
}
