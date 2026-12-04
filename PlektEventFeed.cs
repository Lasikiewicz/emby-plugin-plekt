using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Keeps each Emby user's recent Plekt events in memory so that user's own Plekt can read
/// them from <c>GET /Plekt/Events</c>, with no webhook address set up on the server.
/// </summary>
/// <remarks>
/// Each user keeps at most <see cref="MaxEventsPerUser"/> events and nothing older than
/// <see cref="MaxAge"/>. Sequence numbers increase across all users for the life of the
/// plugin load, identified by <see cref="BootId"/>. A reader only ever sees its own events.
/// </remarks>
public sealed class PlektEventFeed
{
    /// <summary>The most events kept per user.</summary>
    public const int MaxEventsPerUser = 200;

    /// <summary>The longest a long poll may wait, in seconds.</summary>
    public const int MaxWaitSeconds = 25;

    /// <summary>The most long polls allowed to wait at once across all users.</summary>
    public const int MaxWaiters = 100;

    /// <summary>The most long polls one user may have waiting at once.</summary>
    public const int MaxWaitersPerUser = 4;

    /// <summary>The seconds a refused poll is asked to wait before trying again.</summary>
    public const int BusyRetryAfterSeconds = 5;

    /// <summary>The oldest event kept.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);

    private readonly object _lock = new();
    private readonly Dictionary<string, UserBuffer> _users = new(StringComparer.Ordinal);
    private readonly Func<bool> _enabled;
    private readonly Func<DateTimeOffset> _clock;
    private long _seq;
    private int _waiters;

    /// <summary>Initializes a new instance of the <see cref="PlektEventFeed"/> class.</summary>
    /// <param name="enabled">Reads the owner's switch for the feed.</param>
    /// <param name="clock">The current time, replaceable in tests.</param>
    public PlektEventFeed(Func<bool> enabled, Func<DateTimeOffset>? clock = null)
    {
        _enabled = enabled;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Gets the feed shared by the event pipeline and the REST endpoint for this plugin load.</summary>
    public static PlektEventFeed Shared { get; } = new(() => Plugin.Instance?.UserEventFeedEnabled ?? true);

    /// <summary>Gets a random identifier for this plugin load. It changes when Emby restarts or reloads the plugin.</summary>
    public string BootId { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets whether the owner allows the feed.</summary>
    public bool Enabled
    {
        get
        {
            try
            {
                return _enabled();
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    /// <summary>Normalizes an Emby user ID to the dashless lower-case form the payload uses.</summary>
    /// <param name="userId">The user ID, with or without dashes.</param>
    /// <returns>The normalized ID, or an empty string.</returns>
    public static string NormalizeUserId(string? userId) =>
        (userId ?? string.Empty).Trim().Replace("-", string.Empty).ToLowerInvariant();

    /// <summary>
    /// Buffers a payload for the user named in its <c>User.Id</c>. Does nothing when the
    /// owner turned the feed off. Never throws.
    /// </summary>
    /// <param name="payload">The payload exactly as the webhook sender receives it.</param>
    /// <returns>The event's sequence number, or 0 when it was not buffered.</returns>
    public long Add(Dictionary<string, object?> payload)
    {
        var userId = payload.TryGetValue("User", out var userValue) && userValue is Dictionary<string, object?> user
            && user.TryGetValue("Id", out var id) ? Convert.ToString(id) : null;
        return Add(userId, payload);
    }

    /// <summary>Buffers a payload for one user. Does nothing when the owner turned the feed off.</summary>
    /// <param name="userId">The Emby user the event belongs to.</param>
    /// <param name="payload">The payload exactly as the webhook sender receives it.</param>
    /// <returns>The event's sequence number, or 0 when it was not buffered.</returns>
    public long Add(string? userId, Dictionary<string, object?> payload)
    {
        var key = NormalizeUserId(userId);
        if (key.Length == 0 || payload is null) return 0;

        if (!Enabled)
        {
            Clear();
            return 0;
        }

        TaskCompletionSource<bool> signal;
        long seq;
        lock (_lock)
        {
            var now = _clock();
            var buffer = GetOrCreate(key);
            seq = ++_seq;
            buffer.Events.Enqueue(new FeedEvent(seq, now, payload));
            buffer.LastSeq = seq;
            Prune(buffer, now);

            signal = buffer.Signal;
            buffer.Signal = NewSignal();
        }

        // Wake this user's waiting polls. Continuations run asynchronously, never on Emby's event thread.
        signal.TrySetResult(true);
        return seq;
    }

    /// <summary>
    /// Returns the user's events newer than <paramref name="after"/>, waiting up to
    /// <paramref name="waitSeconds"/> for one to arrive when there are none yet.
    /// </summary>
    /// <param name="userId">The authenticated Emby user. Only this user's events are returned.</param>
    /// <param name="after">The last sequence number the caller has seen, or null for everything buffered.</param>
    /// <param name="waitSeconds">How long to wait for a new event, clamped to 0 to <see cref="MaxWaitSeconds"/>.</param>
    /// <param name="serverId">The Emby server ID to report.</param>
    /// <returns>The response object for <c>GET /Plekt/Events</c>.</returns>
    /// <exception cref="PlektFeedBusyException">Too many polls are already waiting, for this user or in total.</exception>
    public async Task<Dictionary<string, object?>> PollAsync(string userId, long? after, int? waitSeconds, string? serverId)
    {
        var key = NormalizeUserId(userId);
        if (key.Length == 0) throw new ArgumentException("A user is required.", nameof(userId));

        var since = Math.Max(0, after ?? 0);
        var wait = TimeSpan.FromSeconds(Math.Min(MaxWaitSeconds, Math.Max(0, waitSeconds ?? 0)));
        var stopwatch = Stopwatch.StartNew();
        UserBuffer? userBuffer = null;
        try
        {
            while (true)
            {
                if (!Enabled)
                {
                    Clear();
                    return DisabledResponse(serverId);
                }

                Task signal;
                List<FeedEvent> events;
                long latestSeq;
                bool gap;
                var remaining = wait - stopwatch.Elapsed;
                lock (_lock)
                {
                    var buffer = GetOrCreate(key);
                    Prune(buffer, _clock());
                    latestSeq = buffer.LastSeq;

                    // A cursor ahead of this user's latest event comes from an earlier plugin load
                    // (or is wrong): send everything still buffered.
                    var ahead = since > latestSeq;
                    var effectiveAfter = ahead ? 0 : since;
                    events = new List<FeedEvent>();
                    foreach (var item in buffer.Events)
                    {
                        if (item.Seq > effectiveAfter) events.Add(item);
                    }

                    // Sequence numbers are shared by all users, so the caller cannot see drops in them.
                    // Say so when an event of this user newer than the cursor was evicted or cleared.
                    gap = effectiveAfter < buffer.DroppedSeq || (ahead && events.Count > 0);
                    signal = buffer.Signal.Task;

                    if (events.Count == 0 && remaining > TimeSpan.Zero && userBuffer is null)
                    {
                        // Waiting holds no thread, but cap the number of open polls all the same.
                        if (_waiters >= MaxWaiters || buffer.Waiters >= MaxWaitersPerUser) throw new PlektFeedBusyException();
                        _waiters++;
                        buffer.Waiters++;
                        userBuffer = buffer;
                    }
                }

                if (events.Count > 0 || remaining <= TimeSpan.Zero) return EnabledResponse(serverId, latestSeq, gap, events);

                using var cancel = new CancellationTokenSource();
                var delay = Task.Delay(remaining, cancel.Token);
                await Task.WhenAny(signal, delay).ConfigureAwait(false);
                cancel.Cancel();
            }
        }
        finally
        {
            if (userBuffer is not null)
            {
                lock (_lock)
                {
                    _waiters--;
                    userBuffer.Waiters--;
                }
            }
        }
    }

    /// <summary>Builds the response sent when the owner turned the feed off.</summary>
    /// <param name="serverId">The Emby server ID.</param>
    /// <returns>The response object.</returns>
    public static Dictionary<string, object?> DisabledResponse(string? serverId) => new()
    {
        ["enabled"] = false,
        ["pluginVersion"] = PlektPayloadBuilder.PluginVersion,
        ["serverId"] = serverId,
    };

    private Dictionary<string, object?> EnabledResponse(string? serverId, long latestSeq, bool gap, List<FeedEvent> events)
    {
        var list = new List<Dictionary<string, object?>>(events.Count);
        foreach (var item in events)
        {
            list.Add(new Dictionary<string, object?> { ["seq"] = item.Seq, ["payload"] = item.Payload });
        }

        return new Dictionary<string, object?>
        {
            ["enabled"] = true,
            ["pluginVersion"] = PlektPayloadBuilder.PluginVersion,
            ["serverId"] = serverId,
            ["bootId"] = BootId,
            ["latestSeq"] = latestSeq,
            ["gap"] = gap,
            ["events"] = list,
        };
    }

    private void Clear()
    {
        lock (_lock)
        {
            foreach (var buffer in _users.Values)
            {
                if (buffer.Events.Count > 0) buffer.DroppedSeq = Math.Max(buffer.DroppedSeq, buffer.LastSeq);
                buffer.Events.Clear();
            }
        }
    }

    private UserBuffer GetOrCreate(string key)
    {
        if (!_users.TryGetValue(key, out var buffer))
        {
            buffer = new UserBuffer();
            _users[key] = buffer;
        }
        return buffer;
    }

    private static void Prune(UserBuffer buffer, DateTimeOffset now)
    {
        while (buffer.Events.Count > MaxEventsPerUser) buffer.DroppedSeq = buffer.Events.Dequeue().Seq;
        while (buffer.Events.Count > 0 && now - buffer.Events.Peek().At > MaxAge) buffer.DroppedSeq = buffer.Events.Dequeue().Seq;
    }

    private static TaskCompletionSource<bool> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FeedEvent
    {
        public FeedEvent(long seq, DateTimeOffset at, Dictionary<string, object?> payload)
        {
            Seq = seq;
            At = at;
            Payload = payload;
        }

        public long Seq { get; }

        public DateTimeOffset At { get; }

        public Dictionary<string, object?> Payload { get; }
    }

    private sealed class UserBuffer
    {
        public Queue<FeedEvent> Events { get; } = new();

        public long LastSeq { get; set; }

        public long DroppedSeq { get; set; }

        public int Waiters { get; set; }

        public TaskCompletionSource<bool> Signal { get; set; } = NewSignal();
    }
}

/// <summary>Thrown when too many polls are already waiting; the endpoint answers HTTP 429.</summary>
public sealed class PlektFeedBusyException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PlektFeedBusyException"/> class.</summary>
    public PlektFeedBusyException()
        : base("Too many Plekt event polls are waiting.")
    {
    }
}
