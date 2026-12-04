using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Hands each built payload to both destinations: the user's event feed and the webhook sender.
/// </summary>
/// <remarks>
/// The feed is filled whether or not any webhook address is set. Webhook delivery is unchanged:
/// the sender receives the same payload object it always did, and a feed problem never stops it.
/// </remarks>
public sealed class PlektEventPipeline
{
    private readonly PlektEventFeed _feed;
    private readonly PlektWebhookSender _sender;
    private readonly ILogger _logger;

    /// <summary>Initializes a new instance of the <see cref="PlektEventPipeline"/> class.</summary>
    /// <param name="feed">The per-user event feed.</param>
    /// <param name="sender">The webhook sender.</param>
    /// <param name="logger">Emby logger.</param>
    public PlektEventPipeline(PlektEventFeed feed, PlektWebhookSender sender, ILogger logger)
    {
        _feed = feed;
        _sender = sender;
        _logger = logger;
    }

    /// <summary>Publishes one event. Returns at once; never throws.</summary>
    /// <param name="payload">The payload from <see cref="PlektPayloadBuilder"/>.</param>
    /// <param name="sentMessage">An info line to log once the webhook delivery succeeds, or null.</param>
    /// <returns>The webhook delivery task, as returned by <see cref="PlektWebhookSender.Enqueue"/>.</returns>
    public Task Publish(Dictionary<string, object?> payload, string? sentMessage = null)
    {
        try
        {
            _feed.Add(payload);
        }
        catch (Exception)
        {
            _logger.Warn("Plekt event feed skipped an event (unexpected error)");
        }

        return _sender.Enqueue(payload, sentMessage);
    }
}
