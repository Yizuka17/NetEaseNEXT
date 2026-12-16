using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NetEaseNEXT.Services;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private async Task RunUnreadNoticeChecksAsync(Action<string, bool, object?> check)
    {
        _sessionReady = _authenticated = true; _accountId = 42;
        _accountLoad?.Cancel(); _inboxCheck?.Cancel(); _inboxTimer.Stop(); _playback.SetVolume(0);
        var oldTheme = _settings.Theme; var oldSize = AppWindow.Size;
        var directory = Path.Combine(SettingsStore.DataDirectory, "unread-notice-audit");
        Directory.CreateDirectory(directory);
        async Task Record(string name)
        {
            if (!Environment.GetCommandLineArgs().Contains("--unread-notice-inspect")) return;
            await File.WriteAllTextAsync(Path.Combine(directory, "stage.json"), JsonSerializer.Serialize(new { name, pid = Environment.ProcessId }));
            var deadline = DateTime.UtcNow.AddSeconds(120);
            var release = Path.Combine(directory, name + ".continue");
            while (!File.Exists(release) && DateTime.UtcNow < deadline) await Task.Delay(100);
            if (!File.Exists(release)) throw new TimeoutException("Unread notice native capture was not acknowledged");
        }
        async Task Trigger(string category)
        {
            await NavigateAsync("settings");
            _pendingUnread.Clear(); _unreadByCategory.Clear();
            _settings.InboxCounterSnapshots.Clear(); _settings.ReadInboxOffsets.Clear(); UpdateUnreadCounts();
            LocalLinkFixtures.UnreadResponse = JsonSerializer.SerializeToElement(new { code = 200, data = new { notice = category == "messages" ? 2 : 0, comment = 0, forward = 0, msg = category == "private" ? 2 : 0 } });
            await CheckUnreadAsync();
        }
        try
        {
            RestoreWindow(); AppWindow.Resize(new(1600, 1400));
            foreach (var theme in new[] { "Dark", "Light" })
            {
                _settings.Theme = theme; ApplyAppearance();
                foreach (var category in new[] { "messages", "private" })
                {
                    await Trigger(category);
                    var name = theme + "-" + category;
                    check(name + " actual unread poll opens the expected notice", PlayerNotice.IsOpen && PlayerNotice.Message == (category == "messages" ? "有新消息" : "有新私信"), PlayerNotice.Message);
                    check(name + " includes View and follows the acrylic theme", PlayerNotice.ActionButton is Button { Content: "查看" } && PlayerNotice.Background is AcrylicBrush && PlayerNotice.ActualTheme == Root.ActualTheme, null);
                    _playerNoticeTimer.Stop(); await Task.Delay(450);
                    await Record(name);
                    AppWindow.Resize(new(1600, 1200)); await Task.Delay(200);
                    AppWindow.Resize(new(1600, 1400)); await Task.Delay(450);
                    check(name + " retains its themed notice and action across layout changes", PlayerNotice.IsOpen && PlayerNotice.ActualTheme == Root.ActualTheme && PlayerNotice.ActionButton is Button { Content: "查看" }, null);
                    await Record(name + "-refreshed");
                    Invoke((Button)PlayerNotice.ActionButton);
                    var navigationDeadline = DateTime.UtcNow.AddSeconds(12);
                    while (_view != category && DateTime.UtcNow < navigationDeadline) await Task.Delay(30);
                    check(name + " View closes the notice and opens the correct inbox", _view == category && !PlayerNotice.IsOpen, _view);
                }
            }
            await Trigger("private");
            check("Unread notice starts its automatic dismissal timer", PlayerNotice.IsOpen && _playerNoticeTimer.IsEnabled, null);
            await Task.Delay(3000);
            check("Unread notice automatically closes and stops its timer", !PlayerNotice.IsOpen && !_playerNoticeTimer.IsEnabled, null);
        }
        finally
        {
            LocalLinkFixtures.UnreadResponse = null; _playerNoticeTimer.Stop(); PlayerNotice.IsOpen = false;
            _settings.Theme = oldTheme; ApplyAppearance(); AppWindow.Resize(oldSize);
        }
    }
}
