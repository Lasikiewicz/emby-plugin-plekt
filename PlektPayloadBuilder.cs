using System;
using System.Collections.Generic;
using System.Globalization;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Session;

namespace Emby.Plugin.Plekt;

/// <summary>Which session manager event a playback payload comes from.</summary>
public enum PlaybackEventKind
{
    /// <summary>ISessionManager.PlaybackStart.</summary>
    Start,

    /// <summary>ISessionManager.PlaybackProgress.</summary>
    Progress,

    /// <summary>ISessionManager.PlaybackStopped.</summary>
    Stop,
}

/// <summary>The playback values carried by a playback payload.</summary>
public sealed class PlaybackDetails
{
    /// <summary>Gets or sets the playback position in ticks.</summary>
    public long? PositionTicks { get; set; }

    /// <summary>Gets or sets whether playback reached completion (stop events only).</summary>
    public bool? PlayedToCompletion { get; set; }

    /// <summary>Gets or sets the play session identifier.</summary>
    public string? PlaySessionId { get; set; }

    /// <summary>Gets or sets the media source run time in ticks.</summary>
    public long? MediaSourceRunTimeTicks { get; set; }

    /// <summary>Gets or sets the Emby session identifier.</summary>
    public string? SessionId { get; set; }

    /// <summary>Gets or sets the device name.</summary>
    public string? DeviceName { get; set; }

    /// <summary>Gets or sets the device identifier.</summary>
    public string? DeviceId { get; set; }

    /// <summary>Gets or sets the client application name.</summary>
    public string? Client { get; set; }

    /// <summary>Gets or sets the client application version.</summary>
    public string? ApplicationVersion { get; set; }
}

/// <summary>
/// Versioned library root attribution resolved from Emby's library manager so
/// Plekt can enforce explicit library selection without an extra API lookup.
/// </summary>
public sealed class LibraryContextDetails
{
    /// <summary>Schema version of the library context payload.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Emby server identity (<c>IServerApplicationHost.SystemId</c>).</summary>
    public string? ServerId { get; set; }

    /// <summary>Native Emby item ID the resolution applies to.</summary>
    public string? ItemId { get; set; }

    /// <summary>Primary resolved native library root ID, if unique.</summary>
    public string? LibraryId { get; set; }

    /// <summary>All resolved native library root IDs for the item.</summary>
    public IReadOnlyList<string> LibraryIds { get; set; } = Array.Empty<string>();

    /// <summary>Descriptive library name (never used for authorization).</summary>
    public string? LibraryName { get; set; }

    /// <summary>Descriptive library collection type, if any.</summary>
    public string? CollectionType { get; set; }

    /// <summary>Explicit resolution status: <c>resolved</c>, <c>ambiguous</c>, or <c>unresolved</c>.</summary>
    public string ResolutionStatus { get; set; } = "unresolved";
}

/// <summary>
/// Builds payloads in the shape of Emby's built-in webhook, which Plekt's
/// <c>parseEmbyWebhook</c> already reads.
/// </summary>
public static class PlektPayloadBuilder
{
    /// <summary>Event name for a played-flag change to played.</summary>
    /// <remarks>
    /// Plekt treats only this name (and userdata-saved) as a played-flag change with no
    /// playback evidence. That is how it recognises its own sync writes, so any other name
    /// would turn them into rewatches.
    /// </remarks>
    public const string MarkPlayedEvent = "item.markplayed";

    /// <summary>Event name for a played-flag change to unplayed.</summary>
    public const string MarkUnplayedEvent = "item.markunplayed";

    /// <summary>
    /// Gets this plugin's version, sent with every event so Plekt can tell when a newer plugin release exists.
    /// </summary>
    public static string PluginVersion { get; } =
        typeof(PlektPayloadBuilder).Assembly.GetName().Version?.ToString() ?? string.Empty;

    /// <summary>
    /// Returns the webhook event name for a session manager playback event.
    /// </summary>
    /// <param name="kind">The session manager event.</param>
    /// <param name="progressEvent">The progress event name Emby reported, if any.</param>
    /// <returns>The event name Plekt expects.</returns>
    public static string PlaybackEventName(PlaybackEventKind kind, ProgressEvent? progressEvent) => kind switch
    {
        PlaybackEventKind.Start => "playback.start",
        PlaybackEventKind.Stop => "playback.stop",
        _ => progressEvent switch
        {
            ProgressEvent.Pause => "playback.pause",
            ProgressEvent.Unpause => "playback.unpause",
            _ => "playback.progress",
        },
    };

    /// <summary>
    /// Returns the webhook event name for a user data save, or null when it is not an
    /// explicit watched or unwatched change.
    /// </summary>
    /// <param name="reason">Why Emby saved the user data.</param>
    /// <param name="played">The saved played flag.</param>
    /// <returns><see cref="MarkPlayedEvent"/>, <see cref="MarkUnplayedEvent"/>, or null.</returns>
    public static string? UserDataEventName(UserDataSaveReason reason, bool played)
    {
        // Playback start, progress and finish also save user data. Only an explicit toggle
        // is the user (or a sync write) changing the canonical watched flag.
        if (reason != UserDataSaveReason.TogglePlayed) return null;
        return played ? MarkPlayedEvent : MarkUnplayedEvent;
    }

    /// <summary>
    /// Keeps a pause or unpause only when the paused state really changed; a repeat becomes
    /// progress. A start resets the key to playing.
    /// </summary>
    /// <param name="eventName">The event name from <see cref="PlaybackEventName"/>.</param>
    /// <param name="key">The throttle key.</param>
    /// <param name="throttle">The per-key state.</param>
    /// <returns>The event name to send.</returns>
    public static string ResolvePauseState(string eventName, string key, ProgressThrottle throttle)
    {
        switch (eventName)
        {
            case "playback.start":
                throttle.PauseStateChanged(key, false);
                return eventName;
            case "playback.pause":
            case "playback.unpause":
                return throttle.PauseStateChanged(key, eventName == "playback.pause") ? eventName : "playback.progress";
            default:
                return eventName;
        }
    }

    /// <summary>Whether a playback event name is throttled progress.</summary>
    /// <param name="eventName">The webhook event name.</param>
    /// <returns>True for <c>playback.progress</c>.</returns>
    public static bool IsThrottledProgress(string eventName) => eventName == "playback.progress";

    /// <summary>
    /// The item id Emby's API and built-in webhook use: the numeric internal id.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The internal id as an invariant string.</returns>
    /// <remarks>
    /// Plekt stores Emby item ids in this form and keys its echo markers on it. The GUID
    /// <see cref="BaseItem.Id"/> would never match them.
    /// </remarks>
    public static string ItemId(BaseItem item) => item.InternalId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The user id in Emby's API form: the GUID without dashes.</summary>
    /// <param name="user">The user.</param>
    /// <returns>The 32-character id.</returns>
    public static string UserId(User user) => user.Id.ToString("N", CultureInfo.InvariantCulture);

    /// <summary>Builds a playback payload.</summary>
    /// <param name="eventName">The webhook event name.</param>
    /// <param name="item">The played item.</param>
    /// <param name="series">The episode's series, if known.</param>
    /// <param name="user">The user the event applies to.</param>
    /// <param name="playback">The playback values.</param>
    /// <param name="now">The send time.</param>
    /// <param name="libraryContext">Optional versioned library root attribution.</param>
    /// <returns>The payload.</returns>
    public static Dictionary<string, object?> BuildPlayback(
        string eventName,
        BaseItem item,
        BaseItem? series,
        User user,
        PlaybackDetails playback,
        DateTimeOffset now,
        LibraryContextDetails? libraryContext = null)
    {
        var payload = CreatePayload(eventName, item, series, user, now, libraryContext);
        payload["Session"] = new Dictionary<string, object?>
        {
            ["Id"] = playback.SessionId,
            ["DeviceName"] = playback.DeviceName,
            ["DeviceId"] = playback.DeviceId,
            ["Client"] = playback.Client,
            ["ApplicationVersion"] = playback.ApplicationVersion,
        };

        var playbackInfo = new Dictionary<string, object?>
        {
            ["PositionTicks"] = playback.PositionTicks,
            ["PlaySessionId"] = playback.PlaySessionId,
        };
        if (playback.PlayedToCompletion.HasValue) playbackInfo["PlayedToCompletion"] = playback.PlayedToCompletion.Value;
        if (playback.MediaSourceRunTimeTicks.HasValue)
        {
            playbackInfo["MediaSource"] = new Dictionary<string, object?> { ["RunTimeTicks"] = playback.MediaSourceRunTimeTicks.Value };
        }
        payload["PlaybackInfo"] = playbackInfo;
        return payload;
    }

    /// <summary>Builds a watched or unwatched payload.</summary>
    /// <param name="eventName"><see cref="MarkPlayedEvent"/> or <see cref="MarkUnplayedEvent"/>.</param>
    /// <param name="item">The item.</param>
    /// <param name="series">The episode's series, if known.</param>
    /// <param name="user">The user whose watched flag changed.</param>
    /// <param name="userData">The saved user data.</param>
    /// <param name="now">The send time.</param>
    /// <param name="libraryContext">Optional versioned library root attribution.</param>
    /// <returns>The payload.</returns>
    public static Dictionary<string, object?> BuildUserData(
        string eventName,
        BaseItem item,
        BaseItem? series,
        User user,
        UserItemData userData,
        DateTimeOffset now,
        LibraryContextDetails? libraryContext = null)
    {
        var payload = CreatePayload(eventName, item, series, user, now, libraryContext);
        var itemData = (Dictionary<string, object?>)payload["Item"]!;

        // Plekt dates a mark-played watch from LastPlayedDate, not from the arrival time.
        itemData["UserData"] = new Dictionary<string, object?>
        {
            ["Played"] = userData.Played,
            ["PlaybackPositionTicks"] = userData.PlaybackPositionTicks,
            ["LastPlayedDate"] = IsoDate(userData.LastPlayedDate),
        };
        return payload;
    }

    private static Dictionary<string, object?> CreatePayload(
        string eventName,
        BaseItem item,
        BaseItem? series,
        User user,
        DateTimeOffset now,
        LibraryContextDetails? libraryContext)
    {
        var itemData = new Dictionary<string, object?>
        {
            ["Id"] = ItemId(item),
            ["Type"] = item.GetType().Name,
            ["Name"] = item.Name,
            ["ProviderIds"] = ProviderIds(item.ProviderIds),
            ["RunTimeTicks"] = item.RunTimeTicks,
            ["ProductionYear"] = item.ProductionYear,
            ["PremiereDate"] = IsoDate(item.PremiereDate),
            ["ParentIndexNumber"] = item.ParentIndexNumber,
            ["IndexNumber"] = item.IndexNumber,
        };

        if (item is Episode episode)
        {
            // SeriesId is the series' internal id, the same form as Item.Id.
            var seriesId = series?.InternalId ?? episode.SeriesId;
            itemData["SeriesId"] = seriesId > 0 ? seriesId.ToString(CultureInfo.InvariantCulture) : null;
            itemData["SeriesName"] = series?.Name ?? episode.SeriesName;
            itemData["SeriesProviderIds"] = series is null ? null : ProviderIds(series.ProviderIds);
            if (episode.IndexNumberEnd.HasValue)
            {
                itemData["IndexNumberEnd"] = episode.IndexNumberEnd.Value;
            }
        }

        var payload = new Dictionary<string, object?>
        {
            ["Event"] = eventName,
            ["Date"] = IsoDate(now),
            ["User"] = new Dictionary<string, object?>
            {
                ["Id"] = UserId(user),
                ["Name"] = user.Name,
            },
            ["Item"] = itemData,
            ["PluginVersion"] = PluginVersion,
        };

        if (libraryContext is not null)
        {
            if (!string.IsNullOrWhiteSpace(libraryContext.ServerId))
            {
                payload["Server"] = new Dictionary<string, object?> { ["Id"] = libraryContext.ServerId };
            }
            payload["LibraryContext"] = new Dictionary<string, object?>
            {
                ["Version"] = libraryContext.Version,
                ["ServerId"] = libraryContext.ServerId,
                ["ItemId"] = libraryContext.ItemId ?? ItemId(item),
                ["LibraryId"] = libraryContext.LibraryId,
                ["LibraryIds"] = libraryContext.LibraryIds,
                ["LibraryName"] = libraryContext.LibraryName,
                ["CollectionType"] = libraryContext.CollectionType,
                ["ResolutionStatus"] = libraryContext.ResolutionStatus,
            };
        }

        return payload;
    }

    private static Dictionary<string, string> ProviderIds(IDictionary<string, string>? providerIds)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (providerIds is null) return result;
        foreach (var entry in providerIds)
        {
            if (!string.IsNullOrWhiteSpace(entry.Value)) result[entry.Key] = entry.Value;
        }
        return result;
    }

    private static string? IsoDate(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
}
