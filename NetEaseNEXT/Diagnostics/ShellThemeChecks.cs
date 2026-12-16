using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using NetEaseNEXT.Services;
using Windows.Graphics;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private async Task RunShellThemeChecksAsync(Action<string, bool, object?> check)
    {
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (Environment.GetCommandLineArgs().Contains("--shell-input-check"))
        {
            RestoreWindow();
            await File.WriteAllTextAsync(Path.Combine(SettingsStore.DataDirectory, "secondary-stage.json"), System.Text.Json.JsonSerializer.Serialize(new { name = "shell-activate", pid = Environment.ProcessId }));
            var deadline = Environment.TickCount64 + 30000;
            while (GetForegroundWindow() != handle && Environment.TickCount64 < deadline) await Task.Delay(30);
            check("Shell check begins with real foreground interaction", GetForegroundWindow() == handle, null);
        }
        var expected = ShellAppearance.IconPath();
        Root.RequestedTheme = ShellAppearance.IsDark ? ElementTheme.Light : ElementTheme.Dark;
        await Task.Delay(100); UpdateAppIcon();
        check("Shell icon follows Windows even when app theme differs", _tray.IconPath == expected && ApplicationIdentity.RegisteredIconPath == expected, new { appTheme = Root.ActualTheme.ToString(), shellTheme = ShellAppearance.Theme.ToString(), icon = _tray.IconPath });
        check("Taskbar relaunch icon matches shell theme", ApplicationIdentity.ReadWindowIconPath(handle) == expected, ApplicationIdentity.ReadWindowIconPath(handle));
        check("SMTC identity survives icon update", ApplicationIdentity.ResolveDisplayName() == "NetEaseNEXT", null);
        check("Both Windows icon sizes are installed", SendMessage(handle, 0x007F, 0, 0) != 0 && SendMessage(handle, 0x007F, 1, 0) != 0, null);
        check("Both transparent icon variants ship", File.Exists(ShellAppearance.IconPath(true)) && File.Exists(ShellAppearance.IconPath(false)) && !File.ReadAllBytes(ShellAppearance.IconPath(true)).SequenceEqual(File.ReadAllBytes(ShellAppearance.IconPath(false))), null);
        foreach (var dark in new[] { false, true })
        {
            var path = ShellAppearance.IconPath(dark);
            ApplicationIdentity.UpdateIcon(handle, path); AppWindow.SetIcon(path); _tray.SetIcon(path);
            check((dark ? "Dark" : "Light") + " shell icon updates window and tray with the appropriate identity", ApplicationIdentity.ReadWindowIconPath(handle) == path && _tray.IconPath == path && (ApplicationIdentity.UsesPackageIdentity || (string?)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Classes\AppUserModelId\" + ApplicationIdentity.Id, "IconUri", "") == path), null);
        }
        UpdateAppIcon();
        await RunNativeMenuChecksAsync(check);
        var alternate = ShellAppearance.IconPath(!ShellAppearance.IsDark);
        ApplicationIdentity.UpdateIcon(handle, alternate); AppWindow.SetIcon(alternate); _tray.SetIcon(alternate);
        SendMessage(handle, 0x031A, 0, 0);
        await Task.Delay(150);
        check("Windows theme notification refreshes icons while hidden", _tray.IconPath == expected && ApplicationIdentity.ReadWindowIconPath(handle) == expected && _hidden && !_timer.IsEnabled, null);
        RestoreWindow(); UpdateAppIcon();
    }

    private async Task RunNativeMenuChecksAsync(Action<string, bool, object?> check, bool checkForeground = true)
    {
        var main = WinRT.Interop.WindowNative.GetWindowHandle(this);
        HideWindow(); await Task.Delay(100);
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest).WorkArea;
        var inspect = Environment.GetCommandLineArgs().Contains("--inspect-layout");
        const int topmostStyle = 0x8;
        var mainWasTopmost = (GetWindowLongPtr(main, -20).ToInt64() & topmostStyle) != 0;
        if (inspect) { AppWindow.Title = "NetEaseNEXT 原生菜单检查"; RestoreWindow(); await Task.Delay(100); }
        foreach (var theme in new[] { ElementTheme.Dark, ElementTheme.Light })
        {
            var point = inspect ? new PointInt32(AppWindow.Position.X + AppWindow.Size.Width / 2, AppWindow.Position.Y + AppWindow.Size.Height / 2) : new PointInt32(area.X + area.Width - 12, area.Y + area.Height - 12);
            _tray.ShowMenu(point, theme);
            var deadline = Environment.TickCount64 + 12000;
            while (_tray.Menu?.IsTracking != true && Environment.TickCount64 < deadline) await Task.Delay(30);
            var opened = _tray.Menu;
            var owner = opened?.Owner ?? 0;
            check(theme + " tray uses WinUI menu controls with native acrylic", opened?.Presenter is { IsLoaded: true } && opened.Backdrop is { NativeProfileReady: true, Kind: "Acrylic" }, null);
            if (checkForeground)
            {
                deadline = Environment.TickCount64 + 1000;
                while (GetForegroundWindow() != owner && _tray.Menu != null && Environment.TickCount64 < deadline) await Task.Delay(20);
                check(theme + " tray surface receives foreground for automatic dismissal", GetForegroundWindow() == owner, new { owner = owner.ToInt64(), foreground = GetForegroundWindow().ToInt64(), visible = IsWindowVisible(owner) });
            }
            check(theme + " tray keeps expected main window visibility", inspect ? IsWindowVisible(main) : !IsWindowVisible(main) && _hidden && !_timer.IsEnabled, null);
            check(theme + " tray is topmost without changing the main window z-order band",
                owner != 0 && (GetWindowLongPtr(owner, -20).ToInt64() & topmostStyle) != 0 &&
                ((GetWindowLongPtr(main, -20).ToInt64() & topmostStyle) != 0) == mainWasTopmost, null);
            check(theme + " tray keeps every command and touch target", opened?.Presenter?.Items.Count == 5 && opened.Presenter.Items.OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItem>().All(i => i.ActualHeight >= 40), null);
            var presenter = opened!.Presenter!;
            var commands = presenter.Items.OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItem>().ToArray();
            var top = commands[0].TransformToVisual(presenter).TransformPoint(new(0, 0)).Y;
            var last = commands[^1];
            var end = last.TransformToVisual(presenter).TransformPoint(new(0, last.ActualHeight)).Y;
            var scale = presenter.XamlRoot.RasterizationScale;
            var clientHeight = opened.ClientSize.Height / scale;
            var clientWidth = opened.ClientSize.Width / scale;
            var bottom = clientHeight - end;
            presenter.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            check(theme + " tray window fits the command labels", Math.Abs(clientWidth - presenter.DesiredSize.Width) < 1.5 &&
                Math.Abs(presenter.ActualWidth - clientWidth) < 1, new { clientWidth, presenter.DesiredSize.Width });
            check(theme + " tray window fits its content with balanced vertical padding", top is >= 0 and <= 8 && bottom is >= 0 and <= 8 &&
                Math.Abs(top - bottom) < 2 && Math.Abs(presenter.ActualHeight - clientHeight) < 1, new { top, bottom, end, presenter.ActualHeight, clientHeight, scale, rowHeights = commands.Select(item => item.ActualHeight).ToArray() });
            var region = CreateRectRgn(0, 0, 0, 0);
            try
            {
                var corner = presenter.CornerRadius;
                var shape = GetWindowRgn(owner, region);
                var clip = opened.ClientBoundsInWindow;
                GetRgnBox(region, out var bounds);
                var fitsClient = bounds.Left == clip.X && bounds.Top == clip.Y &&
                    bounds.Right == clip.X + clip.Width && bounds.Bottom == clip.Y + clip.Height;
                var matches = shape > 0 && fitsClient && PtInRegion(region, clip.X + clip.Width / 2, clip.Y + clip.Height / 2) &&
                    (corner.TopLeft * scale < 3 || !PtInRegion(region, clip.X, clip.Y));
                check(theme + " tray clips the native frame and follows the shared corner setting", corner == _floatingCorner && matches,
                    new { corner, shape, client = new { clip.X, clip.Y, clip.Width, clip.Height }, fitsClient });
            }
            finally { DeleteObject(region); }
            if (inspect) await Task.Delay(TimeSpan.FromSeconds(25));
            _tray.DismissMenu();
            deadline = Environment.TickCount64 + 3000;
            while (_tray.Menu != null && Environment.TickCount64 < deadline) await Task.Delay(20);
            check(theme + " tray releases its window and controller on dismissal", _tray.Menu == null && opened?.Owner == 0 && !IsWindow(owner), null);
            check(theme + " dismissal does not execute a command", _tray.LastCommand == 0, null);
            await Task.Delay(100);
        }
        if (!checkForeground)
        {
            using var menu = new WinUITrayMenu(_settings, _ => { });
            var corners = FloatingCornerPolicy.Resolve(new(8), new(4), -1, "0,8,16,20", -1).Overlay;
            var task = menu.ShowAsync(main, new(area.X + area.Width - 12, area.Y + area.Height - 12), ElementTheme.Dark, corners);
            var deadline = Environment.TickCount64 + 5000;
            while (!menu.IsTracking && !task.IsCompleted && Environment.TickCount64 < deadline) await Task.Delay(20);
            var region = CreateRectRgn(0, 0, 0, 0);
            try
            {
                var clip = menu.ClientBoundsInWindow;
                check("A square corner and three unequal rounded corners reach the actual tray window",
                    menu.IsTracking && menu.Presenter?.CornerRadius == corners && GetWindowRgn(menu.Owner, region) > 0 &&
                    PtInRegion(region, clip.X, clip.Y) && !PtInRegion(region, clip.X + clip.Width - 1, clip.Y) &&
                    !PtInRegion(region, clip.X + clip.Width - 1, clip.Y + clip.Height - 1) && !PtInRegion(region, clip.X, clip.Y + clip.Height - 1), null);
            }
            finally { DeleteObject(region); menu.Dismiss(); await task; }
        }
        _playback.Restore(new());
        foreach (var command in new[] { 2, 3 })
        {
            var invoked = 0;
            Action observed = () => invoked++;
            if (command == 2) _tray.TogglePlayback += observed; else _tray.Next += observed;
            try
            {
                _tray.ShowMenu(new(area.X + area.Width - 12, area.Y + area.Height - 12), ElementTheme.Light);
                var deadline = Environment.TickCount64 + 12000;
                while (_tray.Menu?.IsTracking != true && Environment.TickCount64 < deadline) await Task.Delay(30);
                var item = _tray.Menu!.Presenter!.Items.OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItem>().ElementAt(command - 1);
                var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(item);
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                deadline = Environment.TickCount64 + 3000;
                while (_tray.Menu != null && Environment.TickCount64 < deadline) await Task.Delay(20);
                check("WinUI tray command " + command + " executes exactly once and closes", invoked == 1 && _tray.LastCommand == command && _tray.Menu == null, new { invoked, _tray.LastCommand });
            }
            finally { if (command == 2) _tray.TogglePlayback -= observed; else _tray.Next -= observed; _tray.DismissMenu(); }
        }
        if (inspect) HideWindow();
    }
    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] private static extern int GetWindowRgn(nint window, nint region);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern bool PtInRegion(nint region, int x, int y);
    [StructLayout(LayoutKind.Sequential)] private struct RegionBounds { public int Left, Top, Right, Bottom; }
    [DllImport("gdi32.dll")] private static extern int GetRgnBox(nint region, out RegionBounds bounds);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint region);
}
