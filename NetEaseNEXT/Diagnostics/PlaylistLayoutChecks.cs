using System.Diagnostics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NetEaseNEXT.Models;
using NetEaseNEXT.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private async Task RunPlaylistLayoutChecksAsync(Action<string, bool, object?> check)
    {
        RestoreWindow(); _sessionReady = true;
        _accountLoad?.Cancel(); _inboxCheck?.Cancel(); _playback.SetVolume(0);
        var size = AppWindow.Size;
        var oldOverride = _localLibraryPathOverride;
        var oldLibrary = _localLibrary;
        async Task Wait(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.Elapsed.TotalSeconds < 10) { await Task.Delay(25); Root.UpdateLayout(); }
            if (!condition()) throw new TimeoutException("Playlist layout did not settle.");
        }
        async Task<string> MakeCover(int width, int height)
        {
            using var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            var pixels = new byte[width * height * 4];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var edge = width > height ? x < width / 5 || x >= width * 4 / 5 : y < height / 5 || y >= height * 4 / 5;
                var offset = (y * width + x) * 4;
                pixels[offset] = edge ? (byte)30 : (byte)200;
                pixels[offset + 2] = edge ? (byte)220 : (byte)30;
                pixels[offset + 3] = 255;
            }
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, 96, 96, pixels);
            await encoder.FlushAsync();
            stream.Seek(0);
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[(int)stream.Size]; reader.ReadBytes(bytes);
            return LocalMusicFiles.StoreCover(bytes);
        }
        bool Fitted(Image image, bool wide) => image.Stretch == Stretch.Uniform && Artwork.GetPreserveAspect(image) &&
            image.Source is BitmapImage bitmap && (wide ? bitmap.PixelWidth > 2 * bitmap.PixelHeight : bitmap.PixelHeight > 2 * bitmap.PixelWidth);
        void CheckBackHover(string page)
        {
            var content = FindDescendant<ContentPresenter>(BackButton, element => element.Name == "BareContent");
            var background = content == null ? null : (VisualTreeHelper.GetParent(content) as Grid)?.Background;
            VisualStateManager.GoToState(BackButton, "Normal", false);
            var normalOpacity = content?.Opacity;
            var pointerOver = VisualStateManager.GoToState(BackButton, "PointerOver", false);
            var hoverOpacity = content?.Opacity;
            VisualStateManager.GoToState(BackButton, "Normal", false);
            check(page + " return button dims its icon without a hover background",
                ReferenceEquals(BackButton.Style, PreviousButton.Style) && pointerOver && normalOpacity == 1 && hoverOpacity is > .849 and < .851 &&
                content?.Opacity == 1 && background is SolidColorBrush { Color.A: 0 }, new { normalOpacity, hoverOpacity });
        }
        try
        {
            AppWindow.Resize(new(1600, 1120));
            await NavigateAsync("downloads"); Root.UpdateLayout();
            CheckBackHover("Main window");
            var normal = BackButton.TransformToVisual(Root).TransformBounds(new(0, 0, BackButton.ActualWidth, BackButton.ActualHeight));
            await NavigateAsync("playing"); Root.UpdateLayout();
            CheckBackHover("Detailed playback");
            var player = BackButton.TransformToVisual(Root).TransformBounds(new(0, 0, BackButton.ActualWidth, BackButton.ActualHeight));
            check("Normal and detailed playback routes use the same return-button bounds", normal == player && BackButton.IsEnabled && TitleBrand.Visibility == Visibility.Collapsed, new { normal, player });
            var nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            check("The shared title area still provides a native caption drag region", nonClient.GetRegionRects(NonClientRegionKind.Caption).Length > 0, null);
            SetFullScreen(true); Root.UpdateLayout();
            check("Fullscreen still hides the shared header", WindowChrome.Visibility == Visibility.Collapsed, null);
            SetFullScreen(false); Root.UpdateLayout();
            check("Returning from fullscreen restores the same button bounds", BackButton.TransformToVisual(Root).TransformBounds(new(0, 0, BackButton.ActualWidth, BackButton.ActualHeight)) == normal, null);

            var wide = new Uri(await MakeCover(300, 96)).AbsoluteUri;
            var portraitPath = await MakeCover(96, 300);
            var portrait = new Uri(portraitPath).AbsoluteUri;
            var cdn = "https://p1.music.126.net/cover.jpg?param=192y192";
            check("Fitted covers request a distinct proportional CDN thumbnail", Artwork.CacheRequest(cdn, 192, true).EndsWith("param=192x192", StringComparison.Ordinal) &&
                Artwork.CacheIdentity(cdn, 192, true) != Artwork.CacheIdentity(cdn, 192), null);

            foreach (var page in new[] { "discover", "library" })
            {
                await NavigateAsync(page);
                var playlist = new Playlist(101, "横版封面", wide, "");
                Playlists.Clear(); Playlists.Add(playlist); PlaylistGrid.ScrollIntoView(playlist);
                Image? tile = null;
                await Wait(() => PlaylistGrid.ContainerFromItem(playlist) is DependencyObject item && (tile = FindDescendant<Image>(item)) != null && Artwork.IsReady(tile));
                check(page + " playlist cards preserve wide artwork", Fitted(tile!, true), null);
            }
            _playlistId = 101; await NavigateAsync("playlist");
            Artwork.SetUri(PlaylistDetailCover, wide);
            await Wait(() => Artwork.IsReady(PlaylistDetailCover));
            check("The playlist detail cover preserves wide artwork", Fitted(PlaylistDetailCover, true), null);

            var local = new LocalPlaylist { Name = "竖版封面", CoverPath = portraitPath };
            _localLibraryPathOverride = Path.Combine(_settings.CacheDirectory, "layout-test-local.bin");
            _localLibrary = new() { StoragePath = _localLibraryPathOverride, Playlists = [local] };
            _localLibrary.Save();
            await NavigateAsync("local");
            var card = LocalPlaylistCards.Single(item => item.Id == local.Id);
            LocalPlaylistGrid.ScrollIntoView(card);
            Image? localTile = null;
            await Wait(() => LocalPlaylistGrid.ContainerFromItem(card) is DependencyObject item && (localTile = FindDescendant<Image>(item)) != null && Artwork.IsReady(localTile));
            check("Local playlist cards preserve portrait artwork", Fitted(localTile!, false), null);
            _localPlaylistId = local.Id;
            await NavigateAsync("local-playlist");
            await Wait(() => Artwork.IsReady(LocalPlaylistCover));
            check("The local playlist detail cover preserves portrait artwork", Fitted(LocalPlaylistCover, false) && Artwork.GetUri(LocalPlaylistCover) == portrait, null);
        }
        finally
        {
            if (_fullScreen) SetFullScreen(false);
            StopLocalMonitoring();
            _localLibraryPathOverride = oldOverride; _localLibrary = oldLibrary;
            AppWindow.Resize(size);
        }
    }
}
