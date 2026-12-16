using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace NetEaseNEXT.Services;

// The tray needs a WinUI host even when the main window is hidden.
internal sealed class TrayMenuWindow : Window
{
    internal nint Handle { get; }
    internal bool IsClosed { get; private set; }
    internal SizeInt32 ClientSize
    {
        get { GetClientRect(Handle, out var rect); return new(rect.Right - rect.Left, rect.Bottom - rect.Top); }
    }
    internal RectInt32 ClientBoundsInWindow
    {
        get
        {
            var size = ClientSize;
            var origin = new RegionPoint(0, 0);
            if (!GetWindowRect(Handle, out var outer) || !ClientToScreen(Handle, ref origin))
                return new(0, 0, size.Width, size.Height);
            return new(origin.X - outer.Left, origin.Y - outer.Top, size.Width, size.Height);
        }
    }
    internal TrayMenuWindow(nint owner, ElementTheme theme)
    {
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SetWindowLongPtr(Handle, -8, owner);
        var extended = GetWindowLongPtr(Handle, -20).ToInt64();
        SetWindowLongPtr(Handle, -20, (nint)((extended | 0x80) & ~0x40000L));
        var corner = 1; DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
        var dark = theme == ElementTheme.Dark ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        Closed += (_, _) => IsClosed = true;
    }
    internal void SetCloaked(bool value)
    { var flag = value ? 1 : 0; DwmSetWindowAttribute(Handle, 13, ref flag, sizeof(int)); }
    internal void RevealAndActivate()
    {
        // The notification-area overflow is also topmost. Put the menu above
        // it after WinUI has activated and laid out the owned window.
        SetWindowPos(Handle, new nint(-1), 0, 0, 0, 0, 0x0013); // HWND_TOPMOST, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE
        SetCloaked(false);
        Activate();
        SetForegroundWindow(Handle);
    }
    internal void SetCorners(CornerRadius corners, double scale)
    {
        // DWM can keep a visible frame outside the WinUI client area on
        // Windows 10 even when the overlapped presenter disables its border.
        var client = ClientBoundsInWindow;
        if (client.Width <= 0 || client.Height <= 0) return;
        var limit = Math.Min(client.Width, client.Height) / 2d;
        var points = new List<RegionPoint>();
        void AddCorner(double x, double y, double dip, double startAngle)
        {
            var radius = Math.Min(dip * scale, limit);
            if (radius == 0) { points.Add(new(client.X + (int)x, client.Y + (int)y)); return; }
            var cx = x == 0 ? radius : x - radius;
            var cy = y == 0 ? radius : y - radius;
            var steps = Math.Clamp((int)Math.Ceiling(radius / 2), 4, 32);
            for (var i = 0; i <= steps; i++)
            {
                var angle = startAngle + Math.PI / 2 * i / steps;
                points.Add(new(client.X + (int)Math.Round(cx + Math.Cos(angle) * radius), client.Y + (int)Math.Round(cy + Math.Sin(angle) * radius)));
            }
        }
        AddCorner(0, 0, corners.TopLeft, Math.PI);
        AddCorner(client.Width, 0, corners.TopRight, Math.PI * 1.5);
        AddCorner(client.Width, client.Height, corners.BottomRight, 0);
        AddCorner(0, client.Height, corners.BottomLeft, Math.PI / 2);
        var region = CreatePolygonRgn(points.ToArray(), points.Count, 2);
        // On success Windows owns the region and deletes it with the window.
        if (region != 0 && SetWindowRgn(Handle, region, true) == 0) DeleteObject(region);
    }
    internal void Place(SizeInt32 size, PointInt32 anchor, bool above)
    {
        if (ClientSize != size) AppWindow.ResizeClient(size);
        var work = DisplayArea.GetFromPoint(anchor, DisplayAreaFallback.Nearest).WorkArea;
        var width = AppWindow.Size.Width; var height = AppWindow.Size.Height;
        var x = above ? anchor.X - width : anchor.X - width / 2;
        var y = above ? anchor.Y - height : anchor.Y - height / 2;
        AppWindow.Move(new(Math.Clamp(x, work.X, Math.Max(work.X, work.X + work.Width - width)), Math.Clamp(y, work.Y, Math.Max(work.Y, work.Y + work.Height - height))));
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref RegionPoint point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct RegionPoint(int x, int y)
    { public int X = x, Y = y; }
    [DllImport("gdi32.dll")] private static extern nint CreatePolygonRgn([In] RegionPoint[] points, int count, int fillMode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint region);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, bool redraw);
}
