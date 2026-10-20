using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Serialization;

namespace Emby.Plugin.Plekt;

/// <summary>
/// Posts payloads to Plekt, one at a time and in the order the events happened.
/// </summary>
/// <remarks>
/// Delivery is best-effort: a short timeout, no retry, and nothing thrown back into Emby.
/// Plekt's scheduled Emby sync is the catch-up path for anything missed.
/// </remarks>
public sealed class PlektWebhookSender : IDisposable
{
    private const int MaxPending = 100;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger;
    private readonly IJsonSerializer _json;
    private readonly Func<string> _webhookUrl;
    private readonly HttpClient _client;
    private readonly object _queueLock = new();
    private Task _tail = Task.CompletedTask;
    private int _pending;
    private string? _lastAddressWarning;
    private bool _failing;
    private bool _queueFullWarned;

    /// <summary>Initializes a new instance of the <see cref="PlektWebhookSender"/> class.</summary>
    /// <param name="logger">Emby logger.</param>
    /// <param name="json">Emby's JSON serializer.</param>
    /// <param name="webhookUrl">Reads the configured webhook address.</param>
    /// <param name="handler">The HTTP handler, replaceable in tests.</param>
    public PlektWebhookSender(ILogger logger, IJsonSerializer json, Func<string> webhookUrl, HttpMessageHandler? handler = null)
    {
        _logger = logger;
        _json = json;
        _webhookUrl = webhookUrl;
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
        _client.Timeout = RequestTimeout;
    }

    /// <summary>
    /// Queues a payload for delivery. Returns at once; never throws.
    /// </summary>
    /// <param name="payload">The payload.</param>
    /// <param name="sentMessage">An info line to log once it is delivered, or null.</param>
    /// <returns>A task that completes when this payload's delivery has been attempted.</returns>
    public Task Enqueue(Dictionary<string, object?> payload, string? sentMessage = null)
    {
        var endpoint = Endpoint();
        if (endpoint is null) return Task.CompletedTask;

        string body;
        try
        {
            body = _json.SerializeToString(payload);
        }
        catch (Exception)
        {
            _logger.Warn("Plekt webhook delivery failed (could not build the payload)");
            return Task.CompletedTask;
        }

        lock (_queueLock)
        {
            if (_pending >= MaxPending)
            {
                if (!_queueFullWarned) _logger.Warn("Plekt webhook queue is full; dropping events until Plekt responds");
                _queueFullWarned = true;
                return Task.CompletedTask;
            }
            _pending++;
            _tail = _tail.ContinueWith(_ => PostAsync(endpoint, body, sentMessage), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return _tail;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private Uri? Endpoint()
    {
        var address = _webhookUrl()?.Trim() ?? string.Empty;
        string? problem = null;
        Uri? endpoint = null;
        if (address.Length == 0)
        {
            problem = "Plekt webhook address is not set; no events are sent. Paste it in the Plekt plugin settings.";
        }
        else if (!Uri.TryCreate(address, UriKind.Absolute, out endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps))
        {
            endpoint = null;
            problem = "Plekt webhook address is not a valid http or https address; no events are sent.";
        }

        // Log a bad address once per value, not once per event.
        lock (_queueLock)
        {
            if (problem is not null && _lastAddressWarning != address)
            {
                _lastAddressWarning = address;
                _logger.Warn(problem);
            }
            else if (problem is null)
            {
                _lastAddressWarning = null;
            }
        }
        return endpoint;
    }

    private async Task PostAsync(Uri endpoint, string body, string? sentMessage)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _client.PostAsync(endpoint, content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Failed("HTTP " + (int)response.StatusCode);
                return;
            }
            if (_failing) _logger.Info("Plekt webhook delivery recovered");
            _failing = false;
            if (sentMessage is not null) _logger.Info(sentMessage);
        }
        catch (Exception ex)
        {
            // Never log exception details: transport messages can include the address and its token.
            Failed(ex is TaskCanceledException ? "timeout" : ex is HttpRequestException ? "network error" : "unexpected error");
        }
        finally
        {
            lock (_queueLock)
            {
                _pending--;
                if (_pending < MaxPending / 2) _queueFullWarned = false;
            }
        }
    }

    private void Failed(string reason)
    {
        // Log the first failure in a run of failures, so an offline Plekt does not flood Emby's log.
        if (_failing)
        {
            _logger.Debug("Plekt webhook delivery failed ({0})", reason);
            return;
        }
        _failing = true;
        _logger.Warn("Plekt webhook delivery failed ({0}); further failures are logged at debug level until it recovers", reason);
    }
}
