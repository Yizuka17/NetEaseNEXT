using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using NetEaseNEXT.Models;
using NetEaseNEXT.Services;
using Windows.UI.ViewManagement;

namespace NetEaseNEXT;

public sealed partial class MainWindow
{
    private bool _pageInterrupted, _pageWasAppend;
    private bool CanUseSidebar => _ready && !_selectingNav && (!_runningSmokeTest || _interactiveMotionPreview);
    private async void Navigation_Changed(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!CanUseSidebar) return;
        var view = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        if (view != null && view != _view) await NavigateAsync(view);
    }
    private void Navigation_Invoked(NavigationView sender, NavigationViewItemInvokedEventArgs args) =>
        OpenSidebarTarget(args.IsSettingsInvoked ? "settings" : (args.InvokedItemContainer as NavigationViewItem)?.Tag as string);
    private void OpenSidebarTarget(string? view)
    {
        if (!CanUseSidebar || view == null || view == _view) return;
        var route = _route;
        // An invocation of the selected item has no SelectionChanged event.
        // Let a normal selection change finish before handling that case.
        DispatcherQueue.TryEnqueue(async () =>
        {
            if (CanUseSidebar && ReferenceEquals(route, _route) && view != _view) await NavigateAsync(view);
        });
    }
    private async Task NavigateAsync(string view, bool remember = true, bool backward = false, string cover = "")
    {
        CloseEventPictures();
        _socialResourceLoad?.Cancel();
        CloseRowContextMenu();
        _songDetailLoad?.Cancel(); _songCreditsLoad?.Cancel(); _resourceShareLoad?.Cancel();
        StopDownloadCompletionMotion();
        var expectedCover = _navigationCoverKey switch
        {
            "PlaylistCover" => view is "playlist" or "album" or "programs",
            "ArtistCover" => view == "artist",
            "OnlineCoverReturn" => view is "discover" or "library" or "saved-albums" or "albums" or "artists" or "radio",
            "LocalPlaylistCover" => view == "local-playlist",
            "LocalCoverReturn" => view == "local",
            "PlayerCover" => view == "playing" || _view == "playing",
            _ => false
        };
        if (!expectedCover) CancelCoverTransitions();
        _pageInterrupted = false;
        StopLocalMonitoring();
        _lyricFollowTimer.Stop();
        _playlistQueueLoad?.Cancel(); _trackLocateLoad?.Cancel(); _pageLoad?.Cancel(); _lyricsLoad?.Cancel(); _coverLoad?.Cancel(); _metadataWarmLoad?.Cancel();
        EndTrackBatch(); ResetTrackGesture();
        if (_fullScreen && view != "playing") SetFullScreen(false);
        if (view != _view && (view == "playing" || _view == "playing"))
            PrepareCoverTransition("PlayerCover", view == "playing" ? MiniCover : LargeCover);
        if (remember && _route != null && (_route.View != view || view is "albums" or "album" or "playlist" or "search" or "conversation" or "local-playlist" || view == "artist" && _route.ArtistId != _artistId))
            _history.Push(_route with { Cover = _view is "playlist" or "album" or "programs" ? Artwork.GetUri(PlaylistDetailCover) : _view == "artist" ? Artwork.GetUri(ArtistCover) : _route.Cover });
        if (cover.Length == 0 && expectedCover) cover = _navigationCoverUri ?? "";
        var route = _route = new(view, _playlistId, _artistId, _peerId, _playlistName, _query, _linkedResource, _localPlaylistId, cover);
        _view = view; _offset = 0; _socialCursor = -1;
        ConfigureSocialRefresh();
        ResetPageFooters(); ClearAlbumDetails();
        ConfigureInterfaceMotion();
        if (view == "playlist") { _playlistTrackIds = []; _playlistTrackCount = 0; _resumePlaylistId = _playlistId; _resumePlaylistName = _playlistName; }
        SchedulePlaybackSave();
        if (view == "artist")
        {
            _artistTab = "songs"; _artistOrder = "hot"; _artistHeaderReady = false;
            _changingArtistSort = true; ArtistSongSort.SelectedIndex = 0; _changingArtistSort = false;
        }
        ResetInbox();
        Playlists.Clear(); Tracks.Clear(); Catalog.Clear(); SocialItems.Clear();
        _lyrics.Clear(); LyricsList.ItemsSource = null; _lyricId = 0; Artwork.SetUri(LargeCover, ""); BlurredCover.Source = null;
        Notice.IsOpen = false; EmptyPanel.Visibility = Visibility.Collapsed;
        if (view != "artist") RestoreArtistContent();
        BrowsePanel.Visibility = CatalogPanel.Visibility = TracksPanel.Visibility = SettingsPanel.Visibility = PlayingPanel.Visibility = SocialPanel.Visibility = ArtistPanel.Visibility = DownloadsPanel.Visibility = LocalLibraryPanel.Visibility = Visibility.Collapsed;
        LocalToolbar.Visibility = view == "local-playlist" ? Visibility.Visible : Visibility.Collapsed;
        if (view == "local-playlist") PrepareLocalPlaylistHeader(_localPlaylistId);
        else Artwork.SetUri(LocalPlaylistCover, "");
        _tracksMore = _catalogMore = _socialMore = _playlistsMore = false;
        Nav.Visibility = view == "playing" ? Visibility.Collapsed : Visibility.Visible;
        UpdateWindowChrome();
        CloseQueue(); MovePlayerControls(view == "playing");
        UpdateTimer();
        UpdateLayout();
        PlaylistDetails.Visibility = view is "playlist" or "album" or "programs" ? Visibility.Visible : Visibility.Collapsed;
        _playlistComments = _albumComments = _radioComments = 0;
        _radioSubscribed = _radioSubscribeKnown = false; _radioSubscribers = 0;
        _albumSubscribed = _albumSubscribeKnown = false; UpdateResourceActions();
        CreatePlaylistButton.Visibility = view == "library" ? Visibility.Visible : Visibility.Collapsed;
        if (view is not ("playlist" or "album" or "programs")) { Artwork.SetUri(PlaylistDetailCover, ""); PlaylistDescription.Text = ""; }
        else { Artwork.SetUri(PlaylistDetailCover, cover); PlaylistDetailTitle.Text = _playlistName; PlaylistDescription.Text = PlaylistTags.Text = PlaylistCreator.Text = ""; }
        ExpandDescriptionButton.Visibility = Visibility.Collapsed;
        if (view == "artist")
        {
            Artwork.SetUri(ArtistCover, cover);
            ArtistName.Text = _playlistName; ArtistAlias.Text = ArtistBio.Text = ArtistSongCount.Text = ArtistAlbumCount.Text = "";
        }
        MessageCategory.Visibility = Visibility.Collapsed;
        EventToolbar.Visibility = view == "events" ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.Visibility = view == "discover" ? Visibility.Visible : Visibility.Collapsed;
        ReadAllButton.Visibility = view is "messages" or "private" ? Visibility.Visible : Visibility.Collapsed;
        ReadAllButton.IsEnabled = _api.HasSession && !_markingAllRead;
        EditPlaylistButton.Visibility = DeletePlaylistButton.Visibility = PlaylistOwnerActions.Visibility = Visibility.Collapsed;
        PrivateComposer.Visibility = view == "conversation" ? Visibility.Visible : Visibility.Collapsed;
        PrivateText.Text = "";
        _selectingNav = true;
        var selected = view == "settings" ? Nav.SettingsItem : Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == (view == "event-detail" ? "events" : view == "local-playlist" ? "local" : view));
        if (selected == null && view is not ("messages" or "private" or "conversation")) selected = Nav.SelectedItem;
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>()) if (!ReferenceEquals(item, selected)) item.IsSelected = false;
        if (selected != null) Nav.SelectedItem = selected;
        else if (view is "messages" or "private" or "conversation") Nav.SelectedItem = null;
        _selectingNav = false;
        PageTitle.Text = view switch { "discover" => "发现", "library" => "歌单", "saved-albums" => "收藏的专辑", "artists" or "artist" => "歌手", "playlist" => "歌单", "albums" or "album" or "programs" or "conversation" => _playlistName, "search" => _query, "queue" => "播放列表", "playing" => "正在播放", "settings" => "设置", "events" or "event-detail" => "动态", "song" => "歌曲", "messages" => "消息", "private" => "私信", "radio" => "我的播客", "local" => "本地音乐", "downloads" => "下载管理", _ => "" };
        switch (view)
        {
            case "discover": case "library": BrowsePanel.Visibility = Visibility.Visible; break;
            case "artists": case "albums": case "saved-albums": case "radio": CatalogPanel.Visibility = Visibility.Visible; break;
            case "search": case "playlist": case "album": case "programs": case "queue": case "song": case "local-playlist": TracksPanel.Visibility = Visibility.Visible; break;
            case "local": LocalLibraryPanel.Visibility = Visibility.Visible; break;
            case "downloads": UpdateDownloadLists(); DownloadsPanel.Visibility = Visibility.Visible; break;
            case "playing": PlayingPanel.Visibility = Visibility.Visible; UpdateNowPlaying(); break;
            case "settings": SettingsPanel.Visibility = Visibility.Visible; break;
            case "artist": ArtistPanel.Visibility = Visibility.Visible; HostArtistContent(TracksPanel); break;
            default: SocialPanel.Visibility = Visibility.Visible; break;
        }
        AnimatePageEntrance(view != "playing" && _pendingCoverAnimation == null, backward);
        // Start from the cached bitmap as soon as the destination is laid out;
        // waiting for network data can expire the native connected animation.
        if (_navigationCoverKey == "PlaylistCover" && view is "playlist" or "album" or "programs") StartCoverTransition(PlaylistDetailCover);
        else if (_navigationCoverKey == "ArtistCover" && view == "artist") StartCoverTransition(ArtistCover);
        else if (_navigationCoverKey == "LocalPlaylistCover" && view == "local-playlist") StartCoverTransition(LocalPlaylistCover);
        else if (_navigationCoverKey == "PlayerCover") StartCoverTransition(view == "playing" ? LargeCover : MiniCover);
        else if (view == "local") CompleteLocalCoverReturn();
        await LoadPageAsync(false);
        if (!ReferenceEquals(route, _route)) return;
        // Collapsed page templates are realized only after navigation. Apply the
        // current typography to their action labels as well as existing rows.
        Root.UpdateLayout();
        ApplyTextFont(view == "playing" ? PlayingPanel : view == "artist" ? ArtistPanel : view is "playlist" or "album" or "programs" or "local-playlist" or "queue" or "song" ? TracksPanel : FontHost, new Microsoft.UI.Xaml.Media.FontFamily(_settings.FontFamily));
        if (_view == view && _navigationCoverKey == "OnlineCoverReturn") CompleteOnlineCoverReturn();
        if (_view == "settings" && view == "settings")
        {
            Root.UpdateLayout();
            ConfigureSurfaceTransitions(SettingsPanel, PlayerAnimationEnabled);
        }
    }
    private async Task LoadPageAsync(bool append)
    {
        if (_hidden || _exiting) return;
        var list = ActivePageList();
        if (append && (_pageLoad != null || _trackLocateLoad != null || list == null || !HasMoreFor(list))) return;
        _pageInterrupted = false; _pageWasAppend = append;
        _pageLoad?.Cancel(); using var load = new CancellationTokenSource(); _pageLoad = load;
        SetBusy(!append); EmptyPanel.Visibility = Visibility.Collapsed;
        if (append && list != null) _pageFooters[list].ShowLoading();
        try
        {
            if (_startup != null) await _startup.WaitForPageAsync(_view, load.Token);
            switch (_view)
            {
                case "local": case "local-playlist": await LoadLocalLibraryAsync(load.Token); break;
                case "downloads": break;
                case "discover":
                    var recommendations = await _api.DiscoverAsync(load.Token); load.Token.ThrowIfCancellationRequested();
                    foreach (var item in recommendations) Playlists.Add(item); break;
                case "library":
                    if (!RequireLogin()) break;
                    var accountId = _accountId > 0 ? _accountId : (await GetProfileAsync(load.Token))?.Number("userId") ?? 0;
                    if (accountId == 0) { ShowEmpty("请重新登录", "登录"); break; }
                    var library = await _api.CallCachedAsync("user_playlist", new { uid = accountId, limit = 100, offset = _offset }, load.Token);
                    load.Token.ThrowIfCancellationRequested();
                    var libraryPage = library.GetProperty("playlist"); var existingPlaylists = Playlists.Select(p => p.Id).ToHashSet();
                    foreach (var item in libraryPage.EnumerateArray().Take(10000 - Playlists.Count))
                        if (existingPlaylists.Add(item.Number("id"))) Playlists.Add(Playlist.FromJson(item));
                    _offset += libraryPage.GetArrayLength();
                    _playlistsMore = HasNextPage(library, libraryPage.GetArrayLength(), 100) && _offset < 10000;
                    break;
                case "artists": case "albums":
                    var data = _view switch
                    {
                        "artists" => await _api.CallAsync("top_artists", new { limit = 48, offset = _offset }, load.Token),
                        "albums" => await _api.CallAsync("artist_album", new { id = _artistId, limit = 48, offset = _offset }, load.Token),
                        _ => await _api.CallAsync("dj_recommend", cancellation: load.Token)
                    };
                    load.Token.ThrowIfCancellationRequested();
                    var array = data.GetProperty(_view == "artists" ? "artists" : _view == "albums" ? "hotAlbums" : "djRadios");
                    foreach (var item in array.EnumerateArray()) Catalog.Add(_view == "artists" ? CatalogItem.Artist(item) : _view == "albums" ? CatalogItem.Album(item) : new CatalogItem(item.Number("id"), item.Text("name"), item.Text("picUrl"), "radio", item.TryGetProperty("dj", out var dj) ? dj.Text("nickname") : ""));
                    _offset += array.GetArrayLength(); _catalogMore = HasNextPage(data, array.GetArrayLength(), 48) && Catalog.Count < 1000; break;
                case "saved-albums":
                    if (!RequireLogin()) break;
                    await LoadSavedAlbumsAsync(_api, load.Token);
                    break;
                case "radio":
                    if (!RequireLogin()) break;
                    var subscriptions = await _api.CallAsync("dj_sublist", new { limit = 48, offset = _offset }, load.Token); load.Token.ThrowIfCancellationRequested();
                    if (subscriptions.TryGetProperty("djRadios", out var radios))
                    {
                        foreach (var item in radios.EnumerateArray()) Catalog.Add(new CatalogItem(item.Number("id"), item.Text("name"), item.Text("picUrl"), "radio", Object(item, "dj").Text("nickname")));
                        _offset += radios.GetArrayLength(); _catalogMore = HasNextPage(subscriptions, radios.GetArrayLength(), 48) && Catalog.Count < 1000;
                    }
                    break;
                case "search": case "playlist": case "album": case "programs":
                    var page = new List<Track>();
                    JsonElement pageResponse = default;
                    if (_view == "search") page = await _api.SearchAsync(_query, _offset, load.Token);
                    else if (_view == "playlist")
                    {
                        var details = append ? Task.CompletedTask : LoadPlaylistDetailAsync(load.Token);
                        var songs = _api.PlaylistTracksAsync(_playlistId, _offset, load.Token);
                        await Task.WhenAll(details, songs); page = await songs;
                    }
                    else if (_view == "album")
                    {
                        var album = await _api.CallAsync("album", new { id = _playlistId }, load.Token);
                        load.Token.ThrowIfCancellationRequested();
                        if (album.TryGetProperty("album", out var metadata))
                        {
                            ApplyAlbumDetails(metadata);
                        }
                        page = album.GetProperty("songs").EnumerateArray().Select(Track.FromJson).ToList();
                        await LoadAlbumSubscriptionAsync(_api, _playlistId, load.Token);
                    }
                    else
                    {
                        var radioDetail = append ? Task.CompletedTask : LoadRadioDetailAsync(load.Token);
                        var programPage = _api.CallAsync("dj_program", new { rid = _playlistId, limit = 50, offset = _offset }, load.Token);
                        await Task.WhenAll(radioDetail, programPage); var programs = await programPage;
                        load.Token.ThrowIfCancellationRequested();
                        pageResponse = programs;
                        page = ParseProgramTracks(programs, _playlistName, _playlistId);
                        if (!append && Artwork.GetUri(PlaylistDetailCover).Length == 0 && page.FirstOrDefault() is { } firstProgram) Artwork.SetUri(PlaylistDetailCover, firstProgram.Cover);
                    }
                    var limit = _view == "playlist" ? 10000 : _view == "album" ? int.MaxValue : 1000;
                    load.Token.ThrowIfCancellationRequested(); if (!append) Tracks.Clear(); foreach (var item in page.Take(limit - Tracks.Count)) Tracks.Add(item);
                    _offset += page.Count;
                    _tracksMore = _view != "album" && HasNextPage(pageResponse, page.Count, _view == "playlist" ? 100 : 50) && Tracks.Count < limit &&
                        (_view != "playlist" || _playlistTrackCount <= 0 || _offset < _playlistTrackCount);
                    TrackCount.Text = $"{(_view == "playlist" && _playlistTrackCount > 0 ? _playlistTrackCount : Tracks.Count)} 首"; break;
                case "song": case "event-detail": await LoadLinkedResourceAsync(load.Token); break;
                case "queue": foreach (var item in _playback.Queue) Tracks.Add(item); TrackCount.Text = $"{Tracks.Count} 首"; break;
                case "playing": await LoadLyricsAsync(); break;
                case "settings": await LoadOutputsAsync(load.Token); break;
                case "artist": await LoadArtistAsync(load.Token); break;
                case "events": case "messages": case "private": case "conversation": if (RequireLogin()) await LoadSocialAsync(load.Token); break;
            }
            if (_view is not ("playing" or "settings" or "artist" or "local" or "local-playlist" or "downloads") && Playlists.Count + Tracks.Count + Catalog.Count + SocialItems.Count == 0 && EmptyPanel.Visibility != Visibility.Visible) ShowEmpty("暂无内容", _view == "queue" ? "发现" : "重试");
            if (!load.IsCancellationRequested && !_hidden && Tracks.Count > 0 && _view is "playlist" or "album" or "search" or "queue")
            { _ = _playback.WarmAsync(Tracks); WarmVisibleMetadata(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!load.IsCancellationRequested)
            {
                if (append && list != null) { _pageFooters[list].ShowFailure(); Log.Write(ex); }
                else { ShowError(ex.Message); if (Playlists.Count + Tracks.Count + Catalog.Count + SocialItems.Count == 0) ShowEmpty("加载失败"); }
            }
        }
        finally
        {
            if (ReferenceEquals(_pageLoad, load))
            {
                _pageLoad = null;
                SetBusy(false);
                if (list != null && !_pageFooters[list].Failed) _pageFooters[list].Clear();
                UpdateTrackLocator(); UpdateResourceActions(); QueueAutoPage();
            }
        }
    }
    private bool RequireLogin() { if (_api.HasSession) return true; ShowEmpty("请先登录", "登录"); return false; }
    private async void Search_Submitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) { if (string.IsNullOrWhiteSpace(args.QueryText)) return; _query = args.QueryText.Trim(); await NavigateAsync("search"); }
    private async void Playlist_Click(object sender, ItemClickEventArgs args) => await OpenOnlinePlaylistAsync((Playlist)args.ClickedItem);
    private async Task OpenOnlinePlaylistAsync(Playlist item)
    {
        if (PlaylistGrid.ContainerFromItem(item) is DependencyObject container && FindDescendant<Microsoft.UI.Xaml.Controls.Image>(container) is Image image && PlayerAnimationEnabled)
        {
            PrepareCoverTransition("PlaylistCover", image, item.Cover);
        }
        else CancelCoverTransitions();
        _playlistId = item.Id; _playlistName = item.Name; await NavigateAsync("playlist", cover: item.Cover);
    }
    private async void Catalog_Click(object sender, ItemClickEventArgs args) => await OpenCatalogCardAsync((CatalogItem)args.ClickedItem);
    private async Task OpenCatalogCardAsync(CatalogItem item)
    {
        if (item.Kind != "mv" && CatalogGrid.ContainerFromItem(item) is DependencyObject container && FindDescendant<Image>(container) is { } image)
            PrepareCoverTransition(item.Kind == "artist" ? "ArtistCover" : "PlaylistCover", image, item.Cover);
        else CancelCoverTransitions();
        await OpenCatalogItemAsync(item);
    }
    private async Task OpenCatalogItemAsync(CatalogItem item)
    {
        _playlistName = item.Name;
        if (item.Kind == "artist") { _artistId = item.Id; await NavigateAsync("artist", cover: item.Cover); }
        else if (item.Kind == "mv") await OpenMvAsync(item);
        else { _playlistId = item.Id; await NavigateAsync(item.Kind == "album" ? "album" : "programs", cover: item.Cover); }
    }
    private async void Track_Click(object sender, ItemClickEventArgs args)
    {
        if (ReferenceEquals(_batchList, TrackList)) return;
        var track = (Track)args.ClickedItem;

        await ActivateTrackAsync(track);
    }
    private async void PlayAll_Click(object sender, RoutedEventArgs args)
        => await PlayAllAsync();
    private async Task PlayAllAsync(ApiClient? source = null)
    {
        if (Tracks.Count == 0) return;
        try
        {
            if (_view == "playlist" && _playlistTrackIds.Length > 0)
            {
                var api = source ?? _api; var route = _route; var ids = _playlistTrackIds; var session = api.Cookie;
                var start = _playback.Mode == "Shuffle" ? Random.Shared.Next(ids.Length) : _playback.Mode == "Reverse" ? ids.Length - 1 : 0;
                var initial = Tracks.ToDictionary(t => t.Id);
                var nearby = ids.Skip(Math.Max(0, start - 2)).Take(5).Where(id => !initial.ContainsKey(id)).ToArray();
                if (nearby.Length > 0)
                {
                    _playlistQueueLoad?.Cancel(); using var load = new CancellationTokenSource(TimeSpan.FromSeconds(30)); _playlistQueueLoad = load;
                    try
                    {
                        var details = await api.CallCachedAsync("song_detail", new { ids = string.Join(',', nearby) }, load.Token);
                        load.Token.ThrowIfCancellationRequested();
                        foreach (var song in details.GetProperty("songs").EnumerateArray().Select(Track.FromJson)) initial[song.Id] = song;
                    }
                    finally { if (ReferenceEquals(_playlistQueueLoad, load)) _playlistQueueLoad = null; }
                }
                if (_hidden || !ReferenceEquals(route, _route) || api.Cookie != session) return;
                if (!initial.TryGetValue(ids[start], out var first)) { ShowError("暂时无法播放这首歌曲，请重试"); return; }
                await PlayContextImmediatelyAsync(first, ids.Where(initial.ContainsKey).Select(id => initial[id]).ToList(), api);
                return;
            }
            var context = await GetPlaybackContextAsync();
            if (context.Count == 0 || _hidden) return;
            var index = _playback.Mode == "Shuffle" ? Random.Shared.Next(context.Count) : _playback.Mode == "Reverse" ? context.Count - 1 : 0;
            await _playback.PlayAsync(context[index], context);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowError(ex.Message); }
    }
    private async void LoadMore_Click(object sender, RoutedEventArgs args) { if (_trackLocateLoad == null) await LoadPageAsync(true); }
    private async void EmptyAction_Click(object sender, RoutedEventArgs args) { if ((string)EmptyAction.Content == "登录") await ShowLoginAsync(); else await NavigateAsync((string)EmptyAction.Content == "发现" ? "discover" : _view, false); }
    private async Task GoBackAsync()
    {
        if (_eventPictureOverlay != null) { CloseEventPictures(); return; }
        if (_fullScreen) { SetFullScreen(false); return; }
        if (!_history.TryPop(out var route))
        {
            // A session restored directly into the player has no previous route.
            if (_view != "playing") return;
            var target = _playback.Current?.IsLocal == true ? "local-playlist"
                : _resumePlaylistId > 0 ? "playlist"
                : _playback.Queue.Count > 0 ? "queue" : "discover";
            _playlistId = _resumePlaylistId;
            _playlistName = _resumePlaylistName;
            await NavigateAsync(target, false, true);
            return;
        }
        if (_view == "local-playlist" && route.View == "local")
        {
            var id = _localPlaylistId;
            PrepareCoverTransition("LocalCoverReturn", LocalPlaylistCover);
            if (_pendingCoverAnimation != null) _returnLocalCoverId = id;
        }
        else if (_view is "playlist" or "album" or "programs" or "artist" && route.View is "discover" or "library" or "saved-albums" or "albums" or "artists" or "radio")
        {
            var id = _view == "artist" ? _artistId : _playlistId;
            PrepareCoverTransition("OnlineCoverReturn", _view == "artist" ? ArtistCover : PlaylistDetailCover);
            if (_pendingCoverAnimation != null) _returnOnlineCoverId = id;
        }
        _playlistId = route.Id; _artistId = route.ArtistId; _peerId = route.PeerId; _playlistName = route.Name; _query = route.Query; _linkedResource = route.Source; _localPlaylistId = route.LocalId;
        await NavigateAsync(route.View, false, true, route.Cover);
    }
    private async void Back_Click(object sender, RoutedEventArgs args) => await GoBackAsync();
    private async void Back_Key(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; await GoBackAsync(); }
    private async void Search_Key(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; await NavigateAsync("discover"); SearchBox.Focus(FocusState.Programmatic); }
    private async void ContextPlay_Click(object sender, RoutedEventArgs args) { if (((FrameworkElement)sender).DataContext is Track track) await _playback.PlayAsync(track); }
    private async void ContextArtist_Click(object sender, RoutedEventArgs args) { if (((FrameworkElement)sender).DataContext is Track track) await OpenArtistAsync(track); }
    private async void ContextAlbum_Click(object sender, RoutedEventArgs args) { if (((FrameworkElement)sender).DataContext is Track track) await OpenTrackAlbumAsync(track); }
    private async Task OpenArtistAsync(Track track) => await ShowTrackArtistsAsync(track);
}
