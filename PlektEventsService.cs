using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Model.Services;

namespace Emby.Plugin.Plekt;

/// <summary>
/// <c>GET /Plekt/Events</c>: the signed-in user's own recent Plekt events.
/// </summary>
[Route("/Plekt/Events", "GET", Summary = "Gets the signed-in user's own recent playback and watched-state events for Plekt")]
[Authenticated]
public sealed class GetPlektEvents
{
    /// <summary>Gets or sets the last sequence number the caller has seen.</summary>
    public long? After { get; set; }

    /// <summary>Gets or sets how many seconds to wait for a new event (0 to 25).</summary>
    public int? Wait { get; set; }
}

/// <summary>
/// Serves <see cref="GetPlektEvents"/> from <see cref="PlektEventFeed.Shared"/>.
/// </summary>
/// <remarks>
/// Emby's <see cref="AuthenticatedAttribute"/> checks the token. The request must also belong
/// to a user: an API key without a user is refused, and a user only ever reads their own events.
/// </remarks>
public sealed class PlektEventsService : IService, IRequiresRequest
{
    private readonly IAuthorizationContext _authorizationContext;
    private readonly IHttpResultFactory _resultFactory;
    private readonly Func<string?> _serverId;
    private readonly IJsonSerializer _json;
    private readonly PlektEventFeed _feed;

    /// <summary>Initializes a new instance of the <see cref="PlektEventsService"/> class.</summary>
    /// <param name="authorizationContext">Emby's authorization context for the request's user.</param>
    /// <param name="resultFactory">Emby's HTTP result factory.</param>
    /// <param name="applicationHost">Emby's server host for reading the stable server ID.</param>
    /// <param name="json">Emby's JSON serializer, the same one the webhook sender uses.</param>
    public PlektEventsService(
        IAuthorizationContext authorizationContext,
        IHttpResultFactory resultFactory,
        IServerApplicationHost applicationHost,
        IJsonSerializer json)
        : this(authorizationContext, resultFactory, () => applicationHost.SystemId, json, PlektEventFeed.Shared)
    {
    }

    internal PlektEventsService(
        IAuthorizationContext authorizationContext,
        IHttpResultFactory resultFactory,
        Func<string?> serverId,
        IJsonSerializer json,
        PlektEventFeed feed)
    {
        _authorizationContext = authorizationContext;
        _resultFactory = resultFactory;
        _serverId = serverId;
        _json = json;
        _feed = feed;
    }

    /// <inheritdoc />
    public IRequest Request { get; set; } = null!;

    /// <summary>Handles <c>GET /Plekt/Events</c>.</summary>
    /// <param name="request">The query values.</param>
    /// <returns>The JSON response.</returns>
    public async Task<object> Get(GetPlektEvents request)
    {
        var response = await GetResponseAsync(request).ConfigureAwait(false);
        var result = _resultFactory.GetResult(Request, response.Body.AsSpan(), "application/json", response.Headers);
        if (response.StatusCode != 200)
        {
            // The result object carries the status Emby writes; set the response too in case it does not.
            if (result is IHttpResult httpResult) httpResult.Status = response.StatusCode;
            if (Request?.Response is not null) Request.Response.StatusCode = response.StatusCode;
        }
        return result;
    }

    /// <summary>Builds the response for the request's user.</summary>
    /// <param name="request">The query values.</param>
    /// <returns>The status code, JSON body and headers.</returns>
    /// <exception cref="SecurityException">The request has no signed-in user.</exception>
    internal async Task<EventsResponse> GetResponseAsync(GetPlektEvents request)
    {
        var userId = RequireUserId(_authorizationContext.GetAuthorizationInfo(Request));
        var headers = new Dictionary<string, string> { ["Cache-Control"] = "no-store" };
        try
        {
            var response = await _feed.PollAsync(userId, request?.After, request?.Wait, _serverId()).ConfigureAwait(false);
            return new EventsResponse(200, _json.SerializeToString(response), headers);
        }
        catch (PlektFeedBusyException)
        {
            // Too many open polls: ask the caller to back off instead of polling again at once.
            var retry = PlektEventFeed.BusyRetryAfterSeconds;
            headers["Retry-After"] = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var body = new Dictionary<string, object?> { ["error"] = "busy", ["retryAfter"] = retry };
            return new EventsResponse(429, _json.SerializeToString(body), headers);
        }
    }

    /// <summary>Returns the request's user ID, or refuses a request that has no user.</summary>
    /// <param name="info">The request's authorization info.</param>
    /// <returns>The user ID in the payload's dashless form.</returns>
    /// <exception cref="SecurityException">The request has no signed-in user, for example a server API key.</exception>
    internal static string RequireUserId(AuthorizationInfo? info)
    {
        var user = info?.User;
        if (user is null || user.Id == Guid.Empty)
        {
            throw new SecurityException("Plekt events need a signed-in Emby user.", SecurityExceptionType.Unauthenticated);
        }

        return PlektPayloadBuilder.UserId(user);
    }
}

/// <summary>A built <c>GET /Plekt/Events</c> response.</summary>
internal sealed class EventsResponse
{
    public EventsResponse(int statusCode, string body, Dictionary<string, string> headers)
    {
        StatusCode = statusCode;
        Body = body;
        Headers = headers;
    }

    public int StatusCode { get; }

    public string Body { get; }

    public Dictionary<string, string> Headers { get; }
}
