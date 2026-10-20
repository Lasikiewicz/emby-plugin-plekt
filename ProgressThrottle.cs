using System;
using System.Collections.Concurrent;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Limits progress events to one per play session, item and user every 30 seconds.
/// </summary>
public sealed class ProgressThrottle
{
    /// <summary>The minimum gap between progress events for one key.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSent = new();
    private readonly ConcurrentDictionary<string, bool> _paused = new();

    /// <summary>
    /// Records the paused state for a key and returns whether it changed.
    /// </summary>
    /// <param name="key">The throttle key.</param>
    /// <param name="paused">The reported paused state.</param>
    /// <returns>True when the state differs from the last one recorded (an unknown key counts as playing).</returns>
    /// <remarks>
    /// Emby's automatic progress reports repeat the last client event name, so every second
    /// after an unpause arrives as another "Unpause". Only a real change is a pause or unpause.
    /// </remarks>
    public bool PauseStateChanged(string key, bool paused)
    {
        var previous = _paused.TryGetValue(key, out var value) && value;
        _paused[key] = paused;
        return previous != paused;
    }

    /// <summary>Builds the throttle key.</summary>
    /// <param name="playSessionId">The play session id.</param>
    /// <param name="itemId">The item id.</param>
    /// <param name="userId">The user id.</param>
    /// <returns>The key.</returns>
    public static string Key(string? playSessionId, string itemId, string userId) => $"{playSessionId}|{itemId}|{userId}";

    /// <summary>Whether a progress event for the key should be sent now, recording it if so.</summary>
    /// <param name="key">The throttle key.</param>
    /// <param name="now">The current time.</param>
    /// <returns>True when the event should be sent.</returns>
    public bool ShouldSend(string key, DateTimeOffset now)
    {
        if (_lastSent.TryGetValue(key, out var last) && now - last < Interval) return false;

        _lastSent[key] = now;
        if (_lastSent.Count > 500)
        {
            // Forget sessions that have been quiet for an hour, so the map cannot grow without bound.
            foreach (var entry in _lastSent)
            {
                if (now - entry.Value > TimeSpan.FromHours(1)) _lastSent.TryRemove(entry.Key, out _);
            }
        }
        return true;
    }

    /// <summary>Forgets a key when its playback stops.</summary>
    /// <param name="key">The throttle key.</param>
    public void Forget(string key)
    {
        _lastSent.TryRemove(key, out _);
        _paused.TryRemove(key, out _);
    }
}
