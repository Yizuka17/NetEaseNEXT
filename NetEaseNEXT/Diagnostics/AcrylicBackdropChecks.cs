using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using NetEaseNEXT.Services;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private bool DialogHasAcrylic => _dialogPopup is
        { IsOpen: true, ShouldConstrainToRootBounds: false, SystemBackdrop: AdjustableBackdrop { Kind: "Acrylic" } }
        || _dialog?.Background is AcrylicBrush { Opacity: 1 };

    private bool HasDialogEdges(Border frame) => _dialogPopup == null
        ? frame.Shadow is ThemeShadow && frame.Translation.Z == 32
        : frame.Shadow == null && frame.Translation.Z == 0 && frame.BorderBrush is SolidColorBrush { Color.A: 0 };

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
            var showing = open();
            if (_dialogPopup != null)
            {
                await Wait(() => _dialog?.IsLoaded == true);
                var initial = FindDescendant<Border>(_dialog!, b => b.Name == "BackgroundElement");
                check(name + " has no template shadow during its opening animation", initial != null && HasDialogEdges(initial), null);
            }
            await Wait(() => _dialogSurfaceReady);
            var dialog = _dialog!;
            var frame = FindDescendant<Border>(dialog, b => b.Name == "BackgroundElement")!;
            check(name + " uses themed acrylic without a second popup shadow", DialogHasAcrylic && HasDialogEdges(frame) && dialog.ActualTheme == Root.ActualTheme, null);
            if (_dialogPopup != null)
                check(name + " uses thin acrylic on its own popup", _dialogPopup.SystemBackdrop is AdjustableBackdrop
                    { NativeProfileReady: true, AcrylicVariant: Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicKind.Thin }
                    && frame.Background is SolidColorBrush { Color.A: < 255 }, null);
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
            check("Floating acrylic retains 85 percent of the previous tint transparency",
                Math.Abs(FloatingAcrylic.TintOpacity(.15) - .2775) < .00001
                && FloatingAcrylic.TintOpacity(1) == 1
                && FloatingAcrylic.WindowTint(new SettingsStore(), ElementTheme.Dark) is SolidColorBrush { Color.A: 59 }, null);
            RestoreWindow(); AppWindow.Resize(new(1600, 1400));
            _settings.Animations = false; ConfigureInterfaceMotion();
            _playlistId = 101; await NavigateAsync("playlist"); var track = Tracks[0]; var tracks = Tracks.ToList();
            _restoringPlayback = true; _playback.Restore(new() { Queue = tracks, CurrentId = track.Id }); _restoringPlayback = false;
            _qualityTrack = track.Id;
            foreach (var theme in new[] { "Dark", "Light" })
            {
                _settings.Theme = theme; ApplyAppearance(); await Task.Delay(250);
                await NavigateAsync("settings");
                if (_settings.Backdrop.StartsWith("Mica") && SystemBackdrop != null)
                    check(theme + " Mica has no explanatory text", MaterialHint.Visibility == Visibility.Collapsed && MaterialHint.Text.Length == 0, null);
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
                var previousTip = ToolTipService.GetToolTip(SongCommentsButton);
                ToolTipService.SetToolTip(SongCommentsButton, null);
                var tip = SetFloatingToolTip(SongCommentsButton, "歌曲评论");
                tip.XamlRoot = Root.XamlRoot;
                tip.PlacementTarget = SongCommentsButton;
                tip.Placement = PlacementMode.Top;
                try
                {
                    SetFloatingToolTip(SongCommentsButton, "查看评论");
                    check("Dynamic tooltip updates preserve the acrylic surface", ReferenceEquals(tip, ToolTipService.GetToolTip(SongCommentsButton)) && tip.Content as string == "查看评论" && tip.Background is AcrylicBrush, null);
                    tip.IsOpen = true; await Wait(() => tip.IsLoaded);
                    var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Single(p => ReferenceEquals(p.Child, tip));
                    if (Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
                    {
                        await Wait(() => popup.SystemBackdrop is AdjustableBackdrop { NativeProfileReady: true });
                        check(theme + " tooltip uses thin acrylic on its actual popup", popup.SystemBackdrop is AdjustableBackdrop
                            { AcrylicVariant: Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicKind.Thin }
                            && tip.Background is SolidColorBrush { Color.A: < 255 }, null);
                    }
                    else check(theme + " tooltip uses in-app acrylic", tip.Background is AcrylicBrush, null);
                    await Record(theme + "-tooltip"); tip.IsOpen = false;
                    await Wait(() => popup.SystemBackdrop == null);
                    check("Closing the tooltip releases its backdrop", popup.SystemBackdrop == null, null);
                }
                finally { tip.IsOpen = false; ToolTipService.SetToolTip(SongCommentsButton, previousTip); }

                var stockTip = new ToolTip { XamlRoot = Root.XamlRoot, Content = "提示", PlacementTarget = SongCommentsButton, Placement = PlacementMode.Top };
                try
                {
                    ToolTipService.SetToolTip(SongCommentsButton, stockTip);
                    stockTip.IsOpen = true; await Wait(() => stockTip.IsLoaded);
                    var layout = FindDescendant<ContentPresenter>(stockTip, p => p.Name == "LayoutRoot");
                    check("A tooltip using the stock WinUI style receives the floating acrylic brush",
                        layout?.Background is AcrylicBrush acrylic && Math.Abs(acrylic.TintOpacity - ((AcrylicBrush)FloatingBackground()).TintOpacity) < .00001,
                        new { brush = layout?.Background?.GetType().Name, opacity = (layout?.Background as AcrylicBrush)?.TintOpacity });
                }
                finally { stockTip.IsOpen = false; ToolTipService.SetToolTip(SongCommentsButton, previousTip); }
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
