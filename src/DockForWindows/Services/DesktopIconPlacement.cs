using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace DockForWindows.Services;

internal static class DesktopIconPlacement
{
    [StructLayout(LayoutKind.Sequential)] internal struct PixelPoint { public int X, Y; public PixelPoint(int x, int y) { X = x; Y = y; } }
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref PixelPoint point);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref PixelPoint point);
    [DllImport("user32.dll")] private static extern nint FindWindowEx(nint parent, nint after, string? name, string? title);
    [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

    // Explorer owns the desktop view; use its public positioning API rather than moving files.
    internal static PixelPoint[] Place(string[] paths, PixelPoint screenPoint)
    {
        object? windows = null, desktop = null, browser = null, viewObject = null, folderObject = null;
        var pidls = new nint[paths.Length];
        nint previousDpi = SetThreadDpiAwarenessContext(new nint(-4));
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!)!;
            object location = 0, root = null!; int unused;
            desktop = ((dynamic)windows).FindWindowSW(ref location, ref root, 8, out unused, 1);
            var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            var browserId = typeof(IShellBrowser).GUID;
            Marshal.ThrowExceptionForHR(((IServiceProvider)desktop).QueryService(ref service, ref browserId, out browser));
            Marshal.ThrowExceptionForHR(((IShellBrowser)browser).QueryActiveShellView(out viewObject));
            var view = (IFolderView)viewObject;
            if (view.GetAutoArrange() == 0) throw new InvalidOperationException("桌面已启用“自动排列图标”，无法按放下位置摆放；文件已恢复显示。");
            Marshal.ThrowExceptionForHR(((IShellViewWindow)viewObject).GetWindow(out var viewWindow));
            nint list = FindWindowEx(viewWindow, 0, "SysListView32", null);
            if (list != 0) viewWindow = list;
            var folderId = typeof(IShellFolder).GUID;
            Marshal.ThrowExceptionForHR(view.GetFolder(ref folderId, out folderObject));
            var folder = (IShellFolder)folderObject;
            Marshal.ThrowExceptionForHR(view.GetSpacing(out var spacing));
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(screenPoint.X, screenPoint.Y)).WorkingArea;
            var minimum = new PixelPoint(area.Left, area.Top); var maximum = new PixelPoint(area.Right, area.Bottom);
            if (!ScreenToClient(viewWindow, ref screenPoint) || !ScreenToClient(viewWindow, ref minimum) || !ScreenToClient(viewWindow, ref maximum))
                throw new InvalidOperationException("无法映射桌面图标的放下位置。");
            var positions = new PixelPoint[paths.Length];
            int columns = Math.Max(1, Math.Min(3, Math.Min(paths.Length, (maximum.X - minimum.X) / Math.Max(1, spacing.X))));
            int rows = (paths.Length + columns - 1) / columns;
            int startX = Math.Clamp(screenPoint.X - spacing.X / 2, minimum.X, Math.Max(minimum.X, maximum.X - columns * spacing.X));
            int startY = Math.Clamp(screenPoint.Y - spacing.Y / 2, minimum.Y, Math.Max(minimum.Y, maximum.Y - rows * spacing.Y));
            for (int i = 0; i < paths.Length; i++)
            {
                uint eaten = 0, attributes = 0;
                Marshal.ThrowExceptionForHR(folder.ParseDisplayName(0, 0, Path.GetFileName(paths[i]), ref eaten, out pidls[i], ref attributes));
                bool visible = false;
                for (int retry = 0; retry < 20; retry++)
                {
                    if (view.GetItemPosition(pidls[i], out _) >= 0) { visible = true; break; }
                    Thread.Sleep(50);
                }
                if (!visible) throw new InvalidOperationException("Explorer 尚未显示恢复的桌面图标，请稍后重试。");
                positions[i] = new PixelPoint(
                    startX + i % columns * spacing.X,
                    startY + i / columns * spacing.Y);
            }
            Marshal.ThrowExceptionForHR(view.SelectAndPositionItems((uint)pidls.Length, pidls, positions, 0x80));
            for (int i = 0; i < pidls.Length; i++)
            {
                Marshal.ThrowExceptionForHR(view.GetItemPosition(pidls[i], out positions[i]));
                if (!ClientToScreen(viewWindow, ref positions[i])) throw new InvalidOperationException("无法读取桌面图标位置。");
            }
            return positions;
        }
        finally
        {
            foreach (nint pidl in pidls) if (pidl != 0) Marshal.FreeCoTaskMem(pidl);
            var released = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (object? value in new[] { folderObject, viewObject, browser, desktop, windows })
                if (value is not null && released.Add(value) && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
            if (previousDpi != 0) SetThreadDpiAwarenessContext(previousDpi);
        }
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider { [PreserveSig] int QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object result); }
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB(); void RemoveMenusSB(); void SetStatusTextSB();
        void EnableModelessSB(); void TranslateAcceleratorSB(); void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out object view);
    }
    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellViewWindow { [PreserveSig] int GetWindow(out nint window); }
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(nint owner, nint context, [MarshalAs(UnmanagedType.LPWStr)] string name, ref uint eaten, out nint pidl, ref uint attributes);
    }
    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode();
        [PreserveSig] int GetFolder(ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object folder);
        void Item(); void ItemCount(); void Items(); void GetSelectionMarkedItem(); void GetFocusedItem();
        [PreserveSig] int GetItemPosition(nint pidl, out PixelPoint point);
        [PreserveSig] int GetSpacing(out PixelPoint point);
        void GetDefaultSpacing();
        [PreserveSig] int GetAutoArrange();
        void SelectItem();
        [PreserveSig] int SelectAndPositionItems(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] nint[] pidls,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] PixelPoint[] points, uint flags);
    }
}
