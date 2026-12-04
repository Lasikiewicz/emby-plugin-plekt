using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Linq;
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
    private readonly Func<string> _additionalWebhookUrls;
    private readonly HttpClient _client;
    private readonly object _queueLock = new();
    private Task _tail = Task.CompletedTask;
    private int _pending;
    private string? _lastAddressWarning;
    private readonly HashSet<string> _failing = new(StringComparer.Ordinal);
    private bool _queueFullWarned;
    private bool _noAddressLogged;

    /// <summary>Initializes a new instance of the <see cref="PlektWebhookSender"/> class.</summary>
    /// <param name="logger">Emby logger.</param>
    /// <param name="json">Emby's JSON serializer.</param>
    /// <param name="webhookUrl">Reads the configured webhook address.</param>
    /// <param name="handler">The HTTP handler, replaceable in tests.</param>
    /// <param name="additionalWebhookUrls">Reads optional semicolon-separated addresses.</param>
    public PlektWebhookSender(ILogger logger, IJsonSerializer json, Func<string> webhookUrl, HttpMessageHandler? handler = null, Func<string>? additionalWebhookUrls = null)
    {
        _logger = logger;
        _json = json;
        _webhookUrl = webhookUrl;
        _additionalWebhookUrls = additionalWebhookUrls ?? (() => string.Empty);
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
        var endpoints = Endpoints(payload);
        if (endpoints.Count == 0) return Task.CompletedTask;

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
            _tail = _tail.ContinueWith(_ => PostAllAsync(endpoints, body, sentMessage), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return _tail;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client.Dispose();

    private List<Uri> Endpoints(Dictionary<string, object?> payload)
    {
        // Additional destinations are scoped to an Emby user ID so other users' activity
        // is never forwarded to them. The original address retains its existing behavior.
        var userId = payload.TryGetValue("User", out var userValue) && userValue is Dictionary<string, object?> user
            && user.TryGetValue("Id", out var id) ? Convert.ToString(id) ?? string.Empty : string.Empty;
        var additions = (_additionalWebhookUrls() ?? string.Empty).Split(';')
            .Select(entry => entry.Split(new[] { '|' }, 2))
            .Where(parts => parts.Length == 2 && !string.IsNullOrWhiteSpace(userId)
                && string.Equals(parts[0].Trim().Replace("-", ""), userId.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
            .Select(parts => parts[1]);
        var addresses = new[] { _webhookUrl() ?? string.Empty }.Concat(additions).ToArray();
        var endpoints = new List<Uri>();
        foreach (var address in addresses.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.Ordinal))
        {
            var endpoint = Endpoint(address);
            if (endpoint != null) endpoints.Add(endpoint);
        }
        if (endpoints.Count == 0 && !addresses.Any(a => !string.IsNullOrWhiteSpace(a))) Endpoint(string.Empty);
        return endpoints;
    }

    private Uri? Endpoint(string address)
    {
        string? problem = null;
        Uri? endpoint = null;
        if (address.Length == 0)
        {
            // No address is a valid setup: users' own Plekt can still read their events from the
            // plugin. Say so once per plugin load, not once per event.
            lock (_queueLock)
            {
                if (!_noAddressLogged)
                {
                    _noAddressLogged = true;
                    _logger.Info("Plekt webhook address is not set; no webhooks are sent. Users' own Plekt can still read their events from the plugin.");
                }
                _lastAddressWarning = null;
            }
            return null;
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out endpoint)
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

    private async Task PostAllAsync(List<Uri> endpoints, string body, string? sentMessage)
    {
        try
        {
            foreach (var endpoint in endpoints) await PostAsync(endpoint, body, sentMessage).ConfigureAwait(false);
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

    private async Task PostAsync(Uri endpoint, string body, string? sentMessage)
    {
        try
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _client.PostAsync(endpoint, content).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                Failed(endpoint, "HTTP " + (int)response.StatusCode);
                return;
            }
            if (_failing.Remove(endpoint.AbsoluteUri)) _logger.Info("Plekt webhook delivery recovered");
            if (sentMessage is not null) _logger.Info(sentMessage);
        }
        catch (Exception ex)
        {
            // Never log exception details: transport messages can include the address and its token.
            Failed(endpoint, ex is TaskCanceledException ? "timeout" : ex is HttpRequestException ? "network error" : "unexpected error");
        }
    }

    private void Failed(Uri endpoint, string reason)
    {
        // Log the first failure in a run of failures, so an offline Plekt does not flood Emby's log.
        if (!_failing.Add(endpoint.AbsoluteUri))
        {
            _logger.Debug("Plekt webhook delivery failed ({0})", reason);
            return;
        }
        _logger.Warn("Plekt webhook delivery failed ({0}); further failures are logged at debug level until it recovers", reason);
    }
}
