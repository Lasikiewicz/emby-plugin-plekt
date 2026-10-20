using System;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Serialization;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Subscribes to Emby's playback and user data events and forwards them to Plekt.
/// </summary>
public sealed class PlektEntryPoint : IServerEntryPoint
{
    private readonly ISessionManager _sessionManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILogger _logger;
    private readonly PlektWebhookSender _sender;
    private readonly ProgressThrottle _throttle = new();

    /// <summary>Initializes a new instance of the <see cref="PlektEntryPoint"/> class.</summary>
    /// <param name="sessionManager">Emby's session manager.</param>
    /// <param name="userDataManager">Emby's user data manager.</param>
    /// <param name="logManager">Emby's log manager.</param>
    /// <param name="jsonSerializer">Emby's JSON serializer.</param>
    public PlektEntryPoint(ISessionManager sessionManager, IUserDataManager userDataManager, ILogManager logManager, IJsonSerializer jsonSerializer)
    {
        _sessionManager = sessionManager;
        _userDataManager = userDataManager;
        _logger = logManager.GetLogger("Plekt");
        _sender = new PlektWebhookSender(_logger, jsonSerializer, () => Plugin.Instance?.WebhookUrl ?? string.Empty);
    }

    /// <inheritdoc />
    public void Run()
    {
        _sessionManager.PlaybackStart += OnPlaybackStart;
        _sessionManager.PlaybackProgress += OnPlaybackProgress;
        _sessionManager.PlaybackStopped += OnPlaybackStopped;
        _userDataManager.UserDataSaved += OnUserDataSaved;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _sessionManager.PlaybackStart -= OnPlaybackStart;
        _sessionManager.PlaybackProgress -= OnPlaybackProgress;
        _sessionManager.PlaybackStopped -= OnPlaybackStopped;
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        _sender.Dispose();
    }

    private void OnPlaybackStart(object? sender, PlaybackProgressEventArgs e) => Guard(() => SendPlayback(PlaybackEventKind.Start, e, null));

    private void OnPlaybackProgress(object? sender, PlaybackProgressEventArgs e) => Guard(() => SendPlayback(PlaybackEventKind.Progress, e, null));

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e) => Guard(() => SendPlayback(PlaybackEventKind.Stop, e, e.PlayedToCompletion));

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e) => Guard(() =>
    {
        if (e.Item is null || e.User is null || e.UserData is null) return;
        var eventName = PlektPayloadBuilder.UserDataEventName(e.SaveReason, e.UserData.Played);
        if (eventName is null) return;

        var payload = PlektPayloadBuilder.BuildUserData(eventName, e.Item, SeriesOf(e.Item), e.User, e.UserData, DateTimeOffset.UtcNow);
        _sender.Enqueue(payload, $"Plekt watched-state change sent ({eventName}, item {PlektPayloadBuilder.ItemId(e.Item)}, save reason {e.SaveReason})");
    });

    private void SendPlayback(PlaybackEventKind kind, PlaybackProgressEventArgs e, bool? playedToCompletion)
    {
        if (e.Item is null || e.Users is null) return;
        var eventName = PlektPayloadBuilder.PlaybackEventName(kind, kind == PlaybackEventKind.Progress ? e.EventName : null);
        var session = e.Session;
        var playback = new PlaybackDetails
        {
            PositionTicks = e.PlaybackPositionTicks,
            PlayedToCompletion = playedToCompletion,
            PlaySessionId = e.PlaySessionId,
            MediaSourceRunTimeTicks = e.MediaSource?.RunTimeTicks,
            SessionId = session?.Id,
            DeviceName = FirstNonEmpty(e.DeviceName, session?.DeviceName),
            DeviceId = FirstNonEmpty(e.DeviceId, session?.DeviceId),
            Client = FirstNonEmpty(e.ClientName, session?.Client),
            ApplicationVersion = session?.ApplicationVersion,
        };

        var itemId = PlektPayloadBuilder.ItemId(e.Item);
        var series = SeriesOf(e.Item);
        foreach (var user in e.Users.Where(u => u is not null))
        {
            // Progress repeats every few seconds per session, so it is throttled. Start, pause,
            // unpause and stop are always sent, so Plekt sees every state change.
            var key = ProgressThrottle.Key(e.PlaySessionId ?? session?.Id, itemId, PlektPayloadBuilder.UserId(user));
            var userEvent = PlektPayloadBuilder.ResolvePauseState(eventName, key, _throttle);
            if (PlektPayloadBuilder.IsThrottledProgress(userEvent) && !_throttle.ShouldSend(key, DateTimeOffset.UtcNow)) continue;
            if (kind == PlaybackEventKind.Stop) _throttle.Forget(key);

            _sender.Enqueue(PlektPayloadBuilder.BuildPlayback(userEvent, e.Item, series, user, playback, DateTimeOffset.UtcNow));
        }
    }

    private BaseItem? SeriesOf(BaseItem item)
    {
        if (item is not Episode episode) return null;
        try
        {
            return episode.Series;
        }
        catch (Exception)
        {
            // The payload still carries SeriesId and SeriesName from the episode itself.
            return null;
        }
    }

    private void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Emby raises these events on its own playback and save paths; never throw into them.
            _logger.Warn("Plekt webhook event skipped (unexpected error)");
        }
    }

    private static string? FirstNonEmpty(string? first, string? second) => string.IsNullOrWhiteSpace(first) ? second : first;
}
