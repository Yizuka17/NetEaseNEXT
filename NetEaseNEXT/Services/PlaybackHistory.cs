namespace NetEaseNEXT.Services;

public sealed partial class PlaybackService
{
    private ApiClient _historyApi = null!;
    private PlaybackHistoryReporter? _history;
    private long _historySongId, _historyTrackId;
    private string _historyCookie = "";
    private readonly System.Diagnostics.Stopwatch _listeningTime = new();
    private bool _historyTrial;
    internal bool HistoryReportingEnabled { get; set; }
    internal int HistoryRecordsSent => _history?.Sent ?? 0;
    private void RecordHistoryStart()
    {
        if (Current?.Id != _historyTrackId)
        {
            _historyTrackId = Current?.Id ?? 0;
            ResetHistoryPlay();
        }
        if (!HistoryReportingEnabled || _historyTrial || !IsPlaying || !_historyApi.HasSession || Current is not { } track ||
            track.ProgramId > 0 || track.PodcastId > 0)
        {
            _listeningTime.Stop();
            return;
        }
        var id = track.IsLocal ? _settings.LocalOnlineInfo && track.HasValidLocalSource() ? track.SourceSongId : 0 : track.Id;
        if (id <= 0) { _listeningTime.Stop(); return; }
        if (id == _historySongId && _historyCookie == _historyApi.Cookie)
        {
            _listeningTime.Start();
            return;
        }
        _historySongId = id; _historyCookie = _historyApi.Cookie;
        _listeningTime.Restart();
        (_history ??= new(_historyApi)).Record(id);
    }
    private void FinishHistoryPlay()
    {
        _listeningTime.Stop();
        var seconds = (int)Math.Min(_listeningTime.Elapsed.TotalSeconds, Duration.TotalSeconds);
        if (HistoryReportingEnabled && seconds > 0 && !_historyTrial && _historySongId > 0 &&
            _historyCookie == _historyApi.Cookie && Current is { } track && (!track.IsLocal || _settings.LocalOnlineInfo && track.HasValidLocalSource()))
            _history?.Record(_historySongId, seconds: seconds);
        ResetHistoryPlay();
    }
    private void ResetHistoryPlay()
    {
        _historySongId = 0;
        _listeningTime.Reset();
    }
}
