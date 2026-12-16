using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using NetEaseNEXT.Services;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private async Task RunAcrylicBackdropChecksAsync(Action<string, bool, object?> check)
    {
        _sessionReady = _authenticated = true; _accountId = 42;
        _accountLoad?.Cancel(); _inboxCheck?.Cancel(); _playback.SetVolume(0);
        var oldTheme = _settings.Theme; var oldAnimations = _settings.Animations; var oldSize = AppWindow.Size;
        var inspect = Environment.GetCommandLineArgs().Contains("--acrylic-backdrop-inspect");
        var directory = Path.Combine(SettingsStore.DataDirectory, "acrylic-backdrop-audit");
        Directory.CreateDirectory(directory);
        async Task Wait(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow.AddSeconds(12);
            // A forced layout can hide the initial backdrop invalidation bug.
            while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(30);
            if (!condition()) throw new TimeoutException("Acrylic audit did not settle");
        }
        async Task Record(string name)
        {
            await Task.Delay(450);
            if (!inspect) return;
            await File.WriteAllTextAsync(Path.Combine(directory, "stage.json"), JsonSerializer.Serialize(new { name, pid = Environment.ProcessId }));
            var release = Path.Combine(directory, name + ".continue");
            var deadline = DateTime.UtcNow.AddSeconds(120);
            while (!File.Exists(release) && DateTime.UtcNow < deadline) await Task.Delay(100);
            if (!File.Exists(release)) throw new TimeoutException("Native capture was not acknowledged: " + name);
        }
        async Task Dialog(string name, Func<Task> open)
        {
            var showing = open(); await Wait(() => _dialogSurfaceReady);
            var dialog = _dialog!;
            var frame = FindDescendant<Border>(dialog, b => b.Name == "BackgroundElement")!;
            check(name + " uses themed in-app acrylic and native shadow", frame.Background is AcrylicBrush && frame.Shadow is ThemeShadow && dialog.ActualTheme == Root.ActualTheme, null);
            await Record(name);
            if (name.EndsWith("-comments-settings"))
            {
                AppWindow.Resize(new(1600, 1200)); await Record(name + "-shrunk");
            }
            dialog.Hide(); await showing;
            AppWindow.Resize(new(1600, 1400));
            check(name + " releases its dialog surface", _dialog == null && !_dialogSurfaceReady, null);
        }
        async Task Popup(string name, Action open, bool menu)
        {
            open();
            await Wait(() => VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => menu ? p.Child is MenuFlyoutPresenter : p.Child is FlyoutPresenter));
            var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Single(p => menu ? p.Child is MenuFlyoutPresenter : p.Child is FlyoutPresenter);
            var presenter = (Control)popup.Child;
            var backdrop = (_rowContextMenu?.SystemBackdrop ?? _activeFlyout?.SystemBackdrop) as AdjustableBackdrop;
            if (menu) await Wait(() => backdrop?.NativeProfileReady == true);
            check(name + " uses a native acrylic popup with translucent tint", menu ? backdrop?.Kind == "Acrylic" && presenter.Background is SolidColorBrush { Color.A: < 255 } : popup.ShouldConstrainToRootBounds && presenter.Background is AcrylicBrush, null);
            await Record(name); popup.IsOpen = false;
            await Wait(() => !presenter.IsLoaded && backdrop?.NativeProfileReady != true);
            check(name + " releases its native backdrop", backdrop?.NativeProfileReady != true, null);
        }
        try
        {
            RestoreWindow(); AppWindow.Resize(new(1600, 1400));
            _settings.Animations = false; ConfigureInterfaceMotion();
            _playlistId = 101; await NavigateAsync("playlist"); var track = Tracks[0]; var tracks = Tracks.ToList();
            _restoringPlayback = true; _playback.Restore(new() { Queue = tracks, CurrentId = track.Id }); _restoringPlayback = false;
            _qualityTrack = track.Id;
            foreach (var theme in new[] { "Dark", "Light" })
            {
                _settings.Theme = theme; ApplyAppearance(); await Task.Delay(250);
                await NavigateAsync("settings");
                await Dialog(theme + "-comments-settings", () => ShowCommentsAsync(SongCommentsSource(track)!));
                await Dialog(theme + "-download-settings", () => ConfirmDownloadsAsync([track]));
                await Popup(theme + "-volume", () => Sound_Click(SoundButton, new()), false);
                await LoadFontsAsync(CancellationToken.None);
                FontCombo.StartBringIntoView(); await Task.Delay(250); FontCombo.IsDropDownOpen = true;
                await Wait(() => SelectorPopup(FontCombo)?.IsOpen == true);
                check(theme + " font dropdown uses native acrylic", SelectorPopup(FontCombo) is { ShouldConstrainToRootBounds: true, Child: { } child } && FindDescendant<Border>(child, b => b.Name == "PopupBorder")?.Background is AcrylicBrush, null);
                await Record(theme + "-font-dropdown"); FontCombo.IsDropDownOpen = false; await Task.Delay(150);
                if (theme == "Light") continue;
                await NavigateAsync("playlist");
                await Dialog(theme + "-information-playlist", () => ShowSongDetailsAsync(track, _api));
                await Dialog(theme + "-favorite-playlist", () => FavoriteTracksAsync([track]));
                await Popup(theme + "-track-context", () => ShowRowContextMenu(CreateTrackMenu(track, TrackList), QualityButton), true);
                await Popup(theme + "-quality", () => Quality_Click(QualityButton, new()), true);
                ShowQueue_Click(QueueButton, new()); await Wait(() => QueuePane.Visibility == Visibility.Visible && QueuePane.ActualHeight > 0);
                check(theme + " queue uses in-app acrylic over the current page", ReferenceEquals(QueuePane.XamlRoot, Root.XamlRoot) && QueuePane.Background is AcrylicBrush, null);
                await Record(theme + "-queue"); ShowQueue_Click(QueueButton, new()); await Wait(() => QueueList.ItemsSource == null);
                await Popup(theme + "-emoji", () => ShowEmojiPicker(SoundButton, new TextBox()), false);
                await NavigateAsync("local");
                await Dialog(theme + "-local-editor", () => EditLocalPlaylistAsync(_localLibrary.Playlists.First(p => p.Id == "preview-a")));
                await NavigateAsync("settings");
                var pictures = ShowEventPicturesAsync([new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png")).AbsoluteUri], 0);
                await Wait(() => _eventPictureOverlay?.IsLoaded == true);
                check(theme + " image viewer uses in-app acrylic", _eventPictureOverlay!.Background is AcrylicBrush, null);
                await Record(theme + "-image-viewer"); CloseEventPictures(); await pictures;
                ShowPlayerMessage("亚克力浮层检查"); _playerNoticeTimer.Stop();
                check(theme + " player notice uses in-app acrylic", PlayerNotice.Background is AcrylicBrush, null);
                await Record(theme + "-player-notice"); PlayerNotice.IsOpen = false;
                var tip = new ToolTip { XamlRoot = Root.XamlRoot, Content = "歌曲评论", PlacementTarget = SongCommentsButton, Placement = PlacementMode.Top };
                var previousTip = ToolTipService.GetToolTip(SongCommentsButton);
                ToolTipService.SetToolTip(SongCommentsButton, tip);
                try
                {
                    PrepareFloatingToolTip(tip); tip.IsOpen = true; await Wait(() => tip.IsLoaded);
                    check(theme + " tooltip uses in-app acrylic", tip.Background is AcrylicBrush, null);
                    await Record(theme + "-tooltip"); tip.IsOpen = false;
                }
                finally { tip.IsOpen = false; ToolTipService.SetToolTip(SongCommentsButton, previousTip); }
            }
        }
        finally
        {
            _restoringPlayback = false; FontCombo.IsDropDownOpen = false;
            _playerNoticeTimer.Stop(); PlayerNotice.IsOpen = false;
            CloseRowContextMenu(); _activeFlyout?.Hide(); CloseQueue(); CloseEventPictures(); _dialog?.Hide(); StopLocalMonitoring();
            _settings.Theme = oldTheme; _settings.Animations = oldAnimations; ApplyAppearance(); AppWindow.Resize(oldSize);
        }
    }
}
