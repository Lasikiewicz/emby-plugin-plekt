using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public sealed class FakeAuthorizationContext : IAuthorizationContext
{
    public AuthorizationInfo? Info { get; set; }
    public AuthorizationInfo GetAuthorizationInfo(object requestContext) => Info!;
    public AuthorizationInfo GetAuthorizationInfo(IRequest requestContext) => Info!;
}

public class EventFeedTests
{
    private const string ServerId = "emby-server-1";
    private static readonly User Alice = new() { Id = Guid.Parse("e241206a-dc4b-40b8-ab7c-02aaadb82404"), Name = "alice" };
    private static readonly User Bob = new() { Id = Guid.Parse("0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9"), Name = "bob" };

    private static string Id(User user) => PlektPayloadBuilder.UserId(user);

    private static Dictionary<string, object?> Payload(User user, string eventName = "playback.start", long position = 1000) =>
        PlektPayloadBuilder.BuildPlayback(eventName, Samples.Movie(), null, user, Samples.Details(position), Samples.Now,
            new LibraryContextDetails { ServerId = ServerId, LibraryId = "3", LibraryIds = new[] { "3" }, LibraryName = "Movies", CollectionType = "movies", ResolutionStatus = "resolved" });

    private static JsonNode Json(object value) => JsonNode.Parse(JsonSerializer.Serialize(value))!;

    private static List<Dictionary<string, object?>> Events(Dictionary<string, object?> response) =>
        (List<Dictionary<string, object?>>)response["events"]!;

    private static List<long> Seqs(Dictionary<string, object?> response) => Events(response).Select(e => (long)e["seq"]!).ToList();

    [Fact]
    public async Task Returns_Only_The_Callers_Events()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Bob));
        feed.Add(Payload(Alice, "playback.pause"));

        var response = await feed.PollAsync(Id(Alice), 0, 0, ServerId);
        var events = Events(response);
        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal(Id(Alice), Json(e["payload"]!)["User"]!["Id"]!.GetValue<string>()));
        Assert.Equal(new long[] { 1, 3 }, Seqs(response));
        Assert.Equal(3L, response["latestSeq"]);

        var bob = await feed.PollAsync(Id(Bob), 0, 0, ServerId);
        Assert.Equal(new long[] { 2 }, Seqs(bob));
        Assert.Equal(2L, bob["latestSeq"]);

        var carol = await feed.PollAsync("ffffffffffffffffffffffffffffffff", 0, 0, ServerId);
        Assert.Empty(Events(carol));
        Assert.Equal(0L, carol["latestSeq"]);
    }

    [Fact]
    public async Task Matches_User_Ids_With_Or_Without_Dashes()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        Assert.Single(Events(await feed.PollAsync(Alice.Id.ToString("D").ToUpperInvariant(), 0, 0, ServerId)));
    }

    [Fact]
    public void Requests_Without_A_User_Are_Refused()
    {
        Assert.Throws<SecurityException>(() => PlektEventsService.RequireUserId(null));
        Assert.Throws<SecurityException>(() => PlektEventsService.RequireUserId(new AuthorizationInfo { Token = "server-api-key" }));
        Assert.Throws<SecurityException>(() => PlektEventsService.RequireUserId(new AuthorizationInfo { User = new User { Id = Guid.Empty } }));
        Assert.Equal(Id(Alice), PlektEventsService.RequireUserId(new AuthorizationInfo { User = Alice, Token = "user-token" }));
    }

    [Fact]
    public async Task Service_Refuses_An_Api_Key_And_Serves_The_Signed_In_User()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Bob));
        var auth = new FakeAuthorizationContext { Info = new AuthorizationInfo { Token = "server-api-key" } };
        var service = new PlektEventsService(auth, null!, () => ServerId, new FakeJson(), feed);

        await Assert.ThrowsAsync<SecurityException>(() => service.GetResponseAsync(new GetPlektEvents()));

        auth.Info = new AuthorizationInfo { User = Bob, Token = "bob-token" };
        var response = await service.GetResponseAsync(new GetPlektEvents { After = 0, Wait = 0 });
        Assert.Equal(200, response.StatusCode);
        var body = JsonNode.Parse(response.Body)!;
        var events = body["events"]!.AsArray();
        Assert.Single(events);
        Assert.Equal(Id(Bob), events[0]!["payload"]!["User"]!["Id"]!.GetValue<string>());
        Assert.Equal(ServerId, body["serverId"]!.GetValue<string>());
        Assert.True(body["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Switched_Off_Returns_Enabled_False_And_Buffers_Nothing()
    {
        var enabled = true;
        var feed = new PlektEventFeed(() => enabled);
        feed.Add(Payload(Alice));
        enabled = false;
        Assert.Equal(0, feed.Add(Payload(Alice, "playback.pause")));

        var response = await feed.PollAsync(Id(Alice), 0, 5, ServerId);
        Assert.Equal(new[] { "enabled", "pluginVersion", "serverId" }, response.Keys.OrderBy(k => k));
        Assert.Equal(false, response["enabled"]);
        Assert.Equal(PlektPayloadBuilder.PluginVersion, response["pluginVersion"]);
        Assert.Equal(ServerId, response["serverId"]);

        // Nothing from before or during the off period is served when the owner turns it back on.
        enabled = true;
        Assert.Empty(Events(await feed.PollAsync(Id(Alice), 0, 0, ServerId)));
        feed.Add(Payload(Alice, "playback.unpause"));
        var events = Events(await feed.PollAsync(Id(Alice), 0, 0, ServerId));
        Assert.Equal("playback.unpause", Json(Assert.Single(events)["payload"]!)["Event"]!.GetValue<string>());
    }

    [Fact]
    public async Task Keeps_At_Most_200_Events_Per_User()
    {
        var feed = new PlektEventFeed(() => true);
        for (var i = 0; i < 250; i++) feed.Add(Payload(Alice, position: i));
        feed.Add(Payload(Bob));

        var seqs = Seqs(await feed.PollAsync(Id(Alice), 0, 0, ServerId));
        Assert.Equal(PlektEventFeed.MaxEventsPerUser, seqs.Count);
        Assert.Equal(51, seqs[0]);
        Assert.Equal(250, seqs[^1]);
        Assert.Single(Events(await feed.PollAsync(Id(Bob), 0, 0, ServerId)));
    }

    [Fact]
    public async Task Drops_Events_Older_Than_15_Minutes()
    {
        var now = Samples.Now;
        var feed = new PlektEventFeed(() => true, () => now);
        feed.Add(Payload(Alice));
        now += TimeSpan.FromMinutes(10);
        feed.Add(Payload(Alice, "playback.pause"));
        now += TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1);

        var response = await feed.PollAsync(Id(Alice), 0, 0, ServerId);
        Assert.Equal(new long[] { 2 }, Seqs(response));
        Assert.Equal(2L, response["latestSeq"]);

        now += TimeSpan.FromMinutes(10);
        var later = await feed.PollAsync(Id(Alice), 0, 0, ServerId);
        Assert.Empty(Events(later));
        Assert.Equal(2L, later["latestSeq"]);
    }

    [Fact]
    public async Task Sequence_Numbers_Increase_Across_Users_And_After_Filters()
    {
        var feed = new PlektEventFeed(() => true);
        var seqs = new List<long>();
        for (var i = 0; i < 6; i++) seqs.Add(feed.Add(Payload(i % 2 == 0 ? Alice : Bob)));
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, seqs);

        Assert.Equal(new long[] { 1, 3, 5 }, Seqs(await feed.PollAsync(Id(Alice), 0, 0, ServerId)));
        Assert.Equal(new long[] { 3, 5 }, Seqs(await feed.PollAsync(Id(Alice), 1, 0, ServerId)));
        Assert.Empty(Seqs(await feed.PollAsync(Id(Alice), 5, 0, ServerId)));
        Assert.Equal(new long[] { 4, 6 }, Seqs(await feed.PollAsync(Id(Bob), 2, 0, ServerId)));
    }

    [Fact]
    public async Task Concurrent_Adds_Get_Unique_Ordered_Sequence_Numbers()
    {
        var feed = new PlektEventFeed(() => true);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 20; i++) feed.Add(Payload(t % 2 == 0 ? Alice : Bob));
        })));

        var alice = Seqs(await feed.PollAsync(Id(Alice), 0, 0, ServerId));
        var bob = Seqs(await feed.PollAsync(Id(Bob), 0, 0, ServerId));
        Assert.Equal(80, alice.Count);
        Assert.Equal(80, bob.Count);
        Assert.Equal(alice.OrderBy(s => s), alice);
        Assert.Equal(bob.OrderBy(s => s), bob);
        Assert.Equal(Enumerable.Range(1, 160).Select(i => (long)i), alice.Concat(bob).OrderBy(s => s));
    }

    [Fact]
    public async Task Cursor_Ahead_Of_The_Buffer_Returns_Everything_Buffered()
    {
        // A cursor from an earlier plugin load can be ahead of this load's sequence numbers.
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Alice, "playback.pause"));
        var response = await feed.PollAsync(Id(Alice), 9000, 0, ServerId);
        Assert.Equal(new long[] { 1, 2 }, Seqs(response));
        Assert.Equal(2L, response["latestSeq"]);
    }

    [Fact]
    public async Task Long_Poll_Wakes_When_The_Users_Event_Arrives()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        var stopwatch = Stopwatch.StartNew();
        var poll = feed.PollAsync(Id(Alice), 1, 20, ServerId);
        await Task.Delay(150);
        Assert.False(poll.IsCompleted);

        // Another user's event does not answer Alice's poll.
        feed.Add(Payload(Bob));
        await Task.Delay(150);
        Assert.False(poll.IsCompleted);

        feed.Add(Payload(Alice, "playback.pause"));
        var response = await poll.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(new long[] { 3 }, Seqs(response));
    }

    [Fact]
    public async Task Long_Poll_Times_Out_With_No_Events()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Bob));
        var stopwatch = Stopwatch.StartNew();
        var response = await feed.PollAsync(Id(Alice), 1, 1, ServerId);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromMilliseconds(900), TimeSpan.FromSeconds(10));
        Assert.Empty(Events(response));
        Assert.Equal(1L, response["latestSeq"]);
        Assert.Equal(true, response["enabled"]);
    }

    [Fact]
    public async Task Zero_Or_Missing_Wait_Answers_At_Once()
    {
        var feed = new PlektEventFeed(() => true);
        var stopwatch = Stopwatch.StartNew();
        Assert.Empty(Events(await feed.PollAsync(Id(Alice), null, null, ServerId)));
        Assert.Empty(Events(await feed.PollAsync(Id(Alice), 0, -5, ServerId)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Polls_Beyond_The_Global_Waiter_Cap_Are_Refused()
    {
        var feed = new PlektEventFeed(() => true);
        var users = Enumerable.Range(0, PlektEventFeed.MaxWaiters / PlektEventFeed.MaxWaitersPerUser)
            .Select(i => Guid.NewGuid().ToString("N")).ToList();
        var waiting = users.SelectMany(u => Enumerable.Range(0, PlektEventFeed.MaxWaitersPerUser).Select(_ => feed.PollAsync(u, 0, 3, ServerId))).ToList();
        Assert.Equal(PlektEventFeed.MaxWaiters, waiting.Count);
        await Task.Delay(100);
        Assert.All(waiting, w => Assert.False(w.IsCompleted));

        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<PlektFeedBusyException>(() => feed.PollAsync(Id(Bob), 0, 3, ServerId));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));

        // A poll that does not wait is never refused.
        Assert.Empty(Events(await feed.PollAsync(Id(Bob), 0, 0, ServerId)));
        var answers = await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.All(answers, a => Assert.Empty(Events(a)));

        // Slots are released once the polls finish.
        Assert.Empty(Events(await feed.PollAsync(Id(Bob), 0, 1, ServerId)));
    }

    [Fact]
    public async Task One_User_May_Have_At_Most_Four_Waiting_Polls()
    {
        var feed = new PlektEventFeed(() => true);
        var waiting = Enumerable.Range(0, PlektEventFeed.MaxWaitersPerUser).Select(_ => feed.PollAsync(Id(Alice), 0, 10, ServerId)).ToList();
        await Task.Delay(100);
        Assert.Equal(4, PlektEventFeed.MaxWaitersPerUser);
        Assert.All(waiting, w => Assert.False(w.IsCompleted));

        await Assert.ThrowsAsync<PlektFeedBusyException>(() => feed.PollAsync(Id(Alice), 0, 10, ServerId));

        // Another user is unaffected by Alice's polls.
        var bob = feed.PollAsync(Id(Bob), 0, 10, ServerId);
        await Task.Delay(50);
        Assert.False(bob.IsCompleted);

        feed.Add(Payload(Alice));
        feed.Add(Payload(Bob));
        var answers = await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(answers, a => Assert.Single(Events(a)));
        Assert.Single(Events(await bob.WaitAsync(TimeSpan.FromSeconds(5))));

        // Alice's slots are free again.
        var again = feed.PollAsync(Id(Alice), 1, 10, ServerId);
        await Task.Delay(50);
        Assert.False(again.IsCompleted);
        feed.Add(Payload(Alice));
        Assert.Single(Events(await again.WaitAsync(TimeSpan.FromSeconds(5))));
    }

    [Fact]
    public async Task Service_Answers_429_With_Retry_After_When_Busy()
    {
        var feed = new PlektEventFeed(() => true);
        var auth = new FakeAuthorizationContext { Info = new AuthorizationInfo { User = Alice } };
        var service = new PlektEventsService(auth, null!, () => ServerId, new FakeJson(), feed);
        var waiting = Enumerable.Range(0, PlektEventFeed.MaxWaitersPerUser).Select(_ => feed.PollAsync(Id(Alice), 0, 10, ServerId)).ToList();
        await Task.Delay(100);

        var busy = await service.GetResponseAsync(new GetPlektEvents { After = 0, Wait = 10 });
        Assert.Equal(429, busy.StatusCode);
        Assert.Equal("5", busy.Headers["Retry-After"]);
        Assert.Equal("busy", JsonNode.Parse(busy.Body)!["error"]!.GetValue<string>());

        feed.Add(Payload(Alice));
        await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(5));
        var ok = await service.GetResponseAsync(new GetPlektEvents { After = 0, Wait = 10 });
        Assert.Equal(200, ok.StatusCode);
        Assert.False(ok.Headers.ContainsKey("Retry-After"));
    }

    [Fact]
    public async Task Gap_Is_False_When_Nothing_Newer_Than_The_Cursor_Was_Dropped()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Bob));
        feed.Add(Payload(Alice));
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 0, 0, ServerId))["gap"]);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 1, 0, ServerId))["gap"]);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 3, 0, ServerId))["gap"]);
    }

    [Fact]
    public async Task Gap_When_The_Count_Limit_Evicted_Events_After_The_Cursor()
    {
        var feed = new PlektEventFeed(() => true);
        for (var i = 0; i < 210; i++) feed.Add(Payload(Alice, position: i));
        Assert.Equal(true, (await feed.PollAsync(Id(Alice), 5, 0, ServerId))["gap"]);
        Assert.Equal(true, (await feed.PollAsync(Id(Alice), 9, 0, ServerId))["gap"]);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 10, 0, ServerId))["gap"]);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 210, 0, ServerId))["gap"]);

        // Another user's evictions never mark a gap for Bob.
        feed.Add(Payload(Bob));
        Assert.Equal(false, (await feed.PollAsync(Id(Bob), 0, 0, ServerId))["gap"]);
    }

    [Fact]
    public async Task Gap_When_The_Age_Limit_Evicted_Events_After_The_Cursor()
    {
        var now = Samples.Now;
        var feed = new PlektEventFeed(() => true, () => now);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Alice, "playback.pause"));
        now += TimeSpan.FromMinutes(16);
        feed.Add(Payload(Alice, "playback.unpause"));

        var behind = await feed.PollAsync(Id(Alice), 1, 0, ServerId);
        Assert.Equal(true, behind["gap"]);
        Assert.Equal(new long[] { 3 }, Seqs(behind));
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 2, 0, ServerId))["gap"]);
    }

    [Fact]
    public async Task Gap_When_The_Cursor_Is_From_An_Earlier_Load()
    {
        var feed = new PlektEventFeed(() => true);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 9000, 0, ServerId))["gap"]);
        feed.Add(Payload(Alice));
        var response = await feed.PollAsync(Id(Alice), 9000, 0, ServerId);
        Assert.Equal(true, response["gap"]);
        Assert.Equal(new long[] { 1 }, Seqs(response));
    }

    [Fact]
    public async Task Gap_After_The_Owner_Switch_Cleared_The_Buffer()
    {
        var enabled = true;
        var feed = new PlektEventFeed(() => enabled);
        feed.Add(Payload(Alice));
        feed.Add(Payload(Alice));
        enabled = false;
        Assert.False(feed.Add(Payload(Alice)) > 0);
        enabled = true;
        Assert.Equal(true, (await feed.PollAsync(Id(Alice), 1, 0, ServerId))["gap"]);
        Assert.Equal(false, (await feed.PollAsync(Id(Alice), 2, 0, ServerId))["gap"]);
    }

    [Fact]
    public void Settings_Save_With_No_Webhook_Address()
    {
        var options = new PluginOptions { WebhookUrl = "" };
        Assert.Empty(options.GetValidationErrors());
        Assert.Equal(string.Empty, options.BuildAdditionalWebhookUrls());
        Assert.True(options.EnableUserEventFeed);
        Assert.Empty(new PluginOptions { WebhookUrl = "   ", EnableUserEventFeed = false }.GetValidationErrors());

        // An incomplete additional row still blocks saving.
        Assert.Single(new PluginOptions { AdditionalUser1 = Id(Alice) }.GetValidationErrors());
    }

    [Fact]
    public async Task BootId_Is_Stable_Within_A_Load()
    {
        var feed = new PlektEventFeed(() => true);
        var first = (string)(await feed.PollAsync(Id(Alice), 0, 0, ServerId))["bootId"]!;
        feed.Add(Payload(Alice));
        var second = (string)(await feed.PollAsync(Id(Alice), 0, 0, ServerId))["bootId"]!;
        Assert.Equal(first, second);
        Assert.Equal(feed.BootId, first);
        Assert.Equal(32, first.Length);
        Assert.NotEqual(first, new PlektEventFeed(() => true).BootId);
        Assert.Same(PlektEventFeed.Shared, PlektEventFeed.Shared);
        Assert.Equal(PlektEventFeed.Shared.BootId, PlektEventFeed.Shared.BootId);
    }

    [Fact]
    public async Task Response_Has_The_Contract_Shape_And_No_Webhook_Address()
    {
        var feed = new PlektEventFeed(() => true);
        feed.Add(Payload(Alice));
        var body = Json(await feed.PollAsync(Id(Alice), 0, 0, ServerId)).AsObject();
        Assert.Equal(new[] { "bootId", "enabled", "events", "gap", "latestSeq", "pluginVersion", "serverId" }, body.Select(p => p.Key).OrderBy(k => k));
        var item = body["events"]!.AsArray().Single()!.AsObject();
        Assert.Equal(new[] { "payload", "seq" }, item.Select(p => p.Key).OrderBy(k => k));
        Assert.DoesNotContain("token", body.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", body.ToJsonString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Feed_Payload_Is_Identical_To_The_Webhook_Payload()
    {
        var handler = new FakeHandler();
        var feed = new PlektEventFeed(() => true);
        using var sender = new PlektWebhookSender(new FakeLogger(), new FakeJson(), () => "https://plekt.example.test/api/webhook?token=abc", handler);
        var pipeline = new PlektEventPipeline(feed, sender, new FakeLogger());

        var data = new UserItemData { Played = true, PlaybackPositionTicks = 0, LastPlayedDate = Samples.Now };
        await pipeline.Publish(Payload(Alice, "playback.stop"));
        await pipeline.Publish(PlektPayloadBuilder.BuildUserData(PlektPayloadBuilder.MarkPlayedEvent, Samples.Episode(), Samples.Series(), Alice, data, Samples.Now,
            new LibraryContextDetails { ServerId = ServerId, ResolutionStatus = "unresolved" }));

        var auth = new FakeAuthorizationContext { Info = new AuthorizationInfo { User = Alice } };
        var service = new PlektEventsService(auth, null!, () => ServerId, new FakeJson(), feed);
        var events = JsonNode.Parse((await service.GetResponseAsync(new GetPlektEvents())).Body)!["events"]!.AsArray();

        Assert.Equal(2, handler.Bodies.Count);
        Assert.Equal(2, events.Count);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(handler.Bodies[i], events[i]!["payload"]!.ToJsonString());
        }
        Assert.Equal(ServerId, events[0]!["payload"]!["Server"]!["Id"]!.GetValue<string>());
        Assert.Equal(PlektPayloadBuilder.PluginVersion, events[0]!["payload"]!["PluginVersion"]!.GetValue<string>());
        Assert.NotNull(events[1]!["payload"]!["LibraryContext"]);
    }

    [Fact]
    public async Task Feed_Fills_With_No_Webhook_Address_And_Delivery_Is_Unchanged()
    {
        var handler = new FakeHandler();
        var feed = new PlektEventFeed(() => true);
        using var sender = new PlektWebhookSender(new FakeLogger(), new FakeJson(), () => "", handler);
        var pipeline = new PlektEventPipeline(feed, sender, new FakeLogger());
        await pipeline.Publish(Payload(Alice));
        Assert.Empty(handler.Bodies);
        Assert.Single(Events(await feed.PollAsync(Id(Alice), 0, 0, ServerId)));

        // With the feed off, webhooks still go out exactly as before.
        var offHandler = new FakeHandler();
        using var offSender = new PlektWebhookSender(new FakeLogger(), new FakeJson(), () => "https://plekt.example.test/api/webhook?token=abc", offHandler);
        var offFeed = new PlektEventFeed(() => false);
        await new PlektEventPipeline(offFeed, offSender, new FakeLogger()).Publish(Payload(Alice));
        Assert.Single(offHandler.Bodies);
    }

    [Fact]
    public void Owner_Switch_Defaults_On()
    {
        Assert.True(new PluginOptions().EnableUserEventFeed);
    }
}
