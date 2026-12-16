using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using NetEaseNEXT.Models;
using NetEaseNEXT.Services;
using Windows.Foundation;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _playlistQueueLoad;
    private async Task<List<Track>> GetPlaybackContextAsync()
    {
        var context = Tracks.ToList();
        if (_view == "artist" && _artistTab == "songs") return await GetArtistPlaybackContextAsync(context);
        if (_view is not ("playlist" or "programs")) return context;
        var view = _view;
        var id = _playlistId; _playlistQueueLoad?.Cancel();
        using var load = new CancellationTokenSource(TimeSpan.FromMinutes(2)); _playlistQueueLoad = load;
        try
        {
            var offset = context.Count;
            var size = view == "programs" ? 50 : 100;
            while (offset % size == 0 && offset > 0 && offset < 10000)
            {
                var page = view == "programs" ? ParseProgramTracks(await _api.CallAsync("dj_program", new { rid = id, limit = 50, offset }, load.Token), _playlistName, id) : await _api.PlaylistTracksAsync(id, offset, load.Token);
                load.Token.ThrowIfCancellationRequested(); context.AddRange(page); offset += page.Count;
                if (page.Count < size) break;
            }
            load.Token.ThrowIfCancellationRequested();
            if (_view != view || _playlistId != id || _hidden) throw new OperationCanceledException();
            return context.DistinctBy(t => t.Id).ToList();
        }
        finally { if (ReferenceEquals(_playlistQueueLoad, load)) _playlistQueueLoad = null; }
    }
    private long _tapTrack, _doubleTrack;
    private long _tapStamp, _doubleStamp;
    private bool _tapWasTouch;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    private void ConnectTrackGestures(ListView list)
    {
        list.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) => _tapWasTouch = args.Pointer.PointerDeviceType == PointerDeviceType.Touch), true);
        list.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(Track_DoubleTapped), true);
    }
    private void ResetTrackGesture() { _tapTrack = _tapStamp = _doubleTrack = _doubleStamp = 0; }
    private void UpdateWindowChrome()
    {
        var player = _view == "playing";
        WindowChrome.Visibility = _fullScreen ? Visibility.Collapsed : Visibility.Visible;
        TitleBrand.Visibility = player ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = player || _history.Count > 0;
        TitleRow.Height = new GridLength(player || _fullScreen ? 0 : 48);
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(true, true);
        // DWMWCP_DEFAULT: DWM owns normal, snapped and maximized window corners.
        var cornerPreference = 0;
        DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(this), 33, ref cornerPreference, sizeof(int));
        if (_fullScreen)
        {
            SetTitleBar(null);
            InputNonClientPointerSource.GetForWindowId(AppWindow.Id).ClearRegionRects(NonClientRegionKind.Caption);
        }
        else SetTitleBar(TitleBar);
    }
    private async Task ActivateTrackAsync(Track track)
    {
        var now = Environment.TickCount64;
        var threshold = _tapWasTouch ? Math.Max(650, GetDoubleClickTime()) : GetDoubleClickTime();
        var doubleTap = _tapTrack == track.Id && now - _tapStamp <= threshold;
        _tapTrack = track.Id; _tapStamp = now;
        if (doubleTap) await ReplaceTrackContextAsync(track);
        else await _playback.PlayAsync(track);
    }
    private async Task ReplaceTrackContextAsync(Track track)
    {
        var now = Environment.TickCount64;
        if (_doubleTrack == track.Id && now - _doubleStamp < 700) return;
        _doubleTrack = track.Id; _doubleStamp = now;
        try { await PlayContextImmediatelyAsync(track); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowError(ex.Message); }
    }
    private async Task PlayContextImmediatelyAsync(Track track, List<Track>? preparedContext = null, ApiClient? source = null)
    {
        var initial = preparedContext ?? Tracks.ToList(); var playlist = _view == "playlist" ? _playlistId : 0;
        var trackIds = _playlistTrackIds.ToArray();
        _playlistQueueLoad?.Cancel();
        await _playback.PlayAsync(track, initial);
        if (_view == "artist" && _artistTab == "songs" && _tracksMore && _playback.Current?.Id == track.Id)
        {
            var artistRevision = _playback.QueueRevision;
            var complete = await GetArtistPlaybackContextAsync(initial);
            _playback.CompleteQueue(complete, artistRevision); return;
        }
        if (_playback.Current?.Id != track.Id || playlist == 0 || initial.Count == 0 || trackIds.Length <= initial.Count) return;
        var revision = _playback.QueueRevision;
        using var load = new CancellationTokenSource(TimeSpan.FromMinutes(2)); _playlistQueueLoad = load;
        try
        {
            var complete = initial.ToDictionary(t => t.Id); var missing = trackIds.Where(id => !complete.ContainsKey(id)).ToArray();
            foreach (var batch in missing.Chunk(500))
            {
                var details = await (source ?? _api).CallCachedAsync("song_detail", new { ids = string.Join(',', batch) }, load.Token); load.Token.ThrowIfCancellationRequested();
                foreach (var song in details.GetProperty("songs").EnumerateArray().Select(Track.FromJson)) complete[song.Id] = song;
            }
            _playback.CompleteQueue(trackIds.Where(complete.ContainsKey).Select(id => complete[id]), revision);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowError(ex.Message); }
        finally { if (ReferenceEquals(_playlistQueueLoad, load)) _playlistQueueLoad = null; }
    }
    private async void Track_DoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, _batchList)) { args.Handled = true; return; }
        var element = args.OriginalSource as DependencyObject;
        while (element != null && (element as FrameworkElement)?.DataContext is not Track) element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element);
        if ((element as FrameworkElement)?.DataContext is not Track track) return;
        args.Handled = true;
        if (ReferenceEquals(sender, TrackList)) await ReplaceTrackContextAsync(track);
        else await _playback.PlayAsync(track);
    }
    private void ContextNext_Click(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is Track track) { _playback.AddNext(track); ShowPlayerMessage("已添加至下一首"); }
    }
    private void ContextRemoveQueue_Click(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not Track track) return;
        if (_playback.Current?.Id == track.Id) { ShowPlayerMessage("正在播放的歌曲暂不能移出"); return; }
        _playback.Remove(track);
        if (_view == "queue") { Tracks.Clear(); foreach (var item in _playback.Queue) Tracks.Add(item); }
    }
    private Track? CurrentTrackInView(Track? current)
    {
        if (current == null) return null;
        if (_view != "local-playlist")
        {
            var exactId = Tracks.FirstOrDefault(t => t.Id == current.Id);
            if (exactId != null || _view == "queue") return exactId;
            var sourceId = SourceSongId(current);
            return sourceId > 0 ? Tracks.FirstOrDefault(t => !t.IsLocal && t.Id == sourceId) : null;
        }
        var path = current.IsLocal ? current.LocalPath : _playback.CurrentDownloadedPath;
        var exact = path == null ? null : Tracks.FirstOrDefault(t => string.Equals(t.LocalPath, path, StringComparison.OrdinalIgnoreCase));
        // When playback identifies a specific downloaded file, never locate a
        // different copy of the same song merely because its source ID matches.
        // Source-ID fallback is only appropriate when no playback path is known.
        if (exact != null || current.IsLocal || path != null) return exact;
        return Tracks.FirstOrDefault(t => t.SourceSongId == current.Id && t.HasValidLocalSource());
    }
    private void UpdateTrackLocator()
    {
        var match = CurrentTrackInView(_playback.Current);
        if (match != null && TrackList.SelectedItem == null && !ReferenceEquals(_batchList, TrackList) &&
            (!_trackSelectionMotion.PlaybackSelection || !ReferenceEquals(_trackSelectionMotion.PlaybackItem, match))) SelectPlayingTrack(TrackList, match);
        var belongs = match != null || _playback.Current is { } current && (_view switch
        {
            "programs" => current.PodcastId == _playlistId,
            "playlist" => _playlistTrackIds.Contains(SourceSongId(current)),
            "artist" => _tracksMore && SourceSongId(current) > 0 && (current.ArtistId == _artistId || current.Artists.Any(artist => artist.Id == _artistId)),
            _ => false
        });
        TrackLocateButton.Visibility = !_hidden && IsTrackLocatorView && belongs ? Visibility.Visible : Visibility.Collapsed;
        TrackLocateButton.IsEnabled = _trackLocateLoad == null && _pageLoad == null && (_view != "playlist" || !_playlistRemovals.Any(t => t.PlaylistId == _playlistId));
        QueueLocateButton.Visibility = _playback.Current != null ? Visibility.Visible : Visibility.Collapsed;
    }
    private bool IsTrackLocatorView => _view is "playlist" or "programs" or "queue" or "local-playlist" || _view == "artist" && _artistTab == "songs";
    private CancellationTokenSource? _trackLocateLoad;
    private async void LocateCurrent_Click(object sender, RoutedEventArgs args) => await LocateCurrentAsync(_api);
    private async Task LocateCurrentAsync(ApiClient api)
    {
        if (_hidden || _trackLocateLoad != null || _pageLoad != null || _view == "playlist" && _playlistRemovals.Any(t => t.PlaylistId == _playlistId) || _playback.Current is not { } current || !IsTrackLocatorView) return;
        using var load = new CancellationTokenSource(); _trackLocateLoad = load;
        var route = _route; var playlist = _playlistId; var ids = _playlistTrackIds; var session = _api.Cookie;
        var sourceId = SourceSongId(current);
        var target = Array.IndexOf(ids, sourceId);
        bool StillCurrent() => !_hidden && !load.IsCancellationRequested && ReferenceEquals(route, _route) && _playlistId == playlist &&
            ReferenceEquals(ids, _playlistTrackIds) && _playback.Current?.Id == current.Id && _api.Cookie == session;
        UpdateTrackLocator();
        try
        {
            while (CurrentTrackInView(current) == null && _view == "artist" && _tracksMore && StillCurrent())
                await LoadArtistSongsAsync(api, load.Token);
            while (CurrentTrackInView(current) == null && _view == "programs" && _tracksMore && StillCurrent())
            {
                var offset = _offset;
                var result = await api.CallAsync("dj_program", new { rid = playlist, limit = 50, offset }, load.Token);
                load.Token.ThrowIfCancellationRequested(); if (!StillCurrent() || offset != _offset) return;
                var page = ParseProgramTracks(result, _playlistName, playlist);
                var loaded = Tracks.Select(t => t.Id).ToHashSet(); foreach (var song in page) if (loaded.Add(song.Id)) Tracks.Add(song);
                _offset += page.Count; _tracksMore = page.Count == 50 && _offset < 10000; TrackCount.Text = $"{Tracks.Count} 首";
            }
            while (CurrentTrackInView(current) == null && _view == "playlist" && target >= _offset && StillCurrent())
            {
                SetBusy(true);
                var offset = _offset;
                var batch = ids.Skip(offset).Take(Math.Min(500, target - offset + 1)).ToArray();
                if (batch.Length == 0) break;
                var result = await api.CallCachedAsync("song_detail", new { ids = string.Join(',', batch) }, load.Token);
                load.Token.ThrowIfCancellationRequested();
                if (!StillCurrent() || offset != _offset) return;
                var songs = result.GetProperty("songs").EnumerateArray().Select(Track.FromJson).DistinctBy(t => t.Id).ToDictionary(t => t.Id);
                var loaded = Tracks.Select(t => t.Id).ToHashSet();
                foreach (var id in batch) if (songs.TryGetValue(id, out var track) && loaded.Add(id)) Tracks.Add(track);
                _offset += batch.Length;
                TrackCount.Text = $"{_playlistTrackCount} 首";
                _tracksMore = _offset < ids.Length;
            }
            if (!StillCurrent()) return;
            var match = CurrentTrackInView(current);
            if (match == null) { ShowError("暂时无法定位这首歌曲，请重试"); return; }
            AllowSelectionReveal(TrackList);
            if (!ReferenceEquals(_batchList, TrackList)) TrackList.SelectedItem = match;
            // Newly appended virtualized rows need a layout frame before their
            // real heights replace ListView's scroll estimates.
            for (var attempt = 0; attempt < 5 && StillCurrent(); attempt++)
            {
                if (!Tracks.Contains(match)) break;
                Root.UpdateLayout(); TrackList.ScrollIntoView(match, ScrollIntoViewAlignment.Leading);
                await Task.Delay(32, load.Token); Root.UpdateLayout();
                if (TrackList.ContainerFromItem(match) is FrameworkElement row)
                {
                    var top = row.TransformToVisual(TrackList).TransformPoint(new Point()).Y;
                    if (top >= -1 && top + row.ActualHeight <= TrackList.ActualHeight + 1) break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (StillCurrent()) ShowError(ex.Message); }
        finally
        {
            if (ReferenceEquals(_trackLocateLoad, load))
            {
                _trackLocateLoad = null;
                if (_pageLoad == null) SetBusy(false);
                UpdateTrackLocator();
            }
        }
    }
    private void QueueLocate_Click(object sender, RoutedEventArgs args)
    {
        AllowSelectionReveal(QueueList);
        var match = _playback.Current == null ? null : _playback.Queue.FirstOrDefault(t => t.Id == _playback.Current.Id);
        if (match == null) return;
        if (!ReferenceEquals(_batchList, QueueList)) QueueList.SelectedItem = match;
        QueueList.ScrollIntoView(match);
    }
}
