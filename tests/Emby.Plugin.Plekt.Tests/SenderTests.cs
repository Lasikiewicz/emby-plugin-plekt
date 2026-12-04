using System.Net;
using System.Text.Json.Nodes;
using MediaBrowser.Model.Logging;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class SenderTests
{
    private const string Token = "s3cr3tT0kenValue";
    private static readonly string ValidUrl = "https://plekt.example.test/api/webhooks/emby?token=" + Token;

    private static Dictionary<string, object?> Payload(int n) => new() { ["Event"] = "playback.start", ["N"] = n };

    private static void AssertNoLeak(FakeLogger log, params string[] addresses)
    {
        foreach (var m in log.AllMessages())
        {
            Assert.DoesNotContain("token=", m, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Token, m);
            foreach (var a in addresses.Where(a => a.Length > 0)) Assert.DoesNotContain(a, m);
        }
    }

    [Fact]
    public async Task Empty_Address_Posts_Nothing_And_Logs_Once_Without_A_Warning()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => "", handler);
        for (var i = 0; i < 5; i++) await sender.Enqueue(Payload(i));
        Assert.Empty(handler.Bodies);
        Assert.Empty(log.Messages(LogSeverity.Warn));
        Assert.Single(log.Messages(LogSeverity.Info));
    }

    [Fact]
    public async Task Missing_Address_Is_Logged_At_Most_Once_Per_Load()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        var address = "";
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => address, handler);
        await sender.Enqueue(Payload(1));
        address = ValidUrl;
        await sender.Enqueue(Payload(2));
        address = "";
        for (var i = 0; i < 5; i++) await sender.Enqueue(Payload(i));
        Assert.Single(handler.Bodies);
        Assert.Single(log.Messages(LogSeverity.Info), m => m.Contains("not set"));
        Assert.Empty(log.Messages(LogSeverity.Warn));
    }

    [Fact]
    public async Task Whitespace_Address_Counts_As_Empty()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => "   ", handler);
        await sender.Enqueue(Payload(1));
        await sender.Enqueue(Payload(2));
        Assert.Empty(handler.Bodies);
        Assert.Empty(log.Messages(LogSeverity.Warn));
        Assert.Single(log.Messages(LogSeverity.Info));
    }

    [Fact]
    public async Task Invalid_Address_Posts_Nothing_One_Warning_Per_Distinct_Value()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        var address = "not a url";
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => address, handler);
        for (var i = 0; i < 3; i++) await sender.Enqueue(Payload(i));
        Assert.Single(log.Messages(LogSeverity.Warn));
        address = "ftp://x/y";
        for (var i = 0; i < 3; i++) await sender.Enqueue(Payload(i));
        Assert.Equal(2, log.Messages(LogSeverity.Warn).Count);
        Assert.Empty(handler.Bodies);
        AssertNoLeak(log, "not a url", "ftp://x/y");
    }

    [Fact]
    public async Task Valid_Address_Posts_In_Enqueue_Order()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler);
        Task last = Task.CompletedTask;
        for (var i = 0; i < 25; i++) last = sender.Enqueue(Payload(i));
        await last;
        Assert.Equal(25, handler.Bodies.Count);
        for (var i = 0; i < 25; i++) Assert.Equal(i, (int)JsonNode.Parse(handler.Bodies[i])!["N"]!);
        Assert.All(handler.Uris, u => Assert.Equal(ValidUrl, u.ToString()));
        Assert.Empty(log.Messages(LogSeverity.Warn));
    }

    [Fact]
    public async Task Sent_Message_Logged_At_Info_On_Success()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler);
        await sender.Enqueue(Payload(1), "Sent it");
        Assert.Contains("Sent it", log.Messages(LogSeverity.Info));
    }

    [Fact]
    public async Task Only_First_Consecutive_Failure_Is_Warn()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler { Throw = _ => true };
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler);
        Task last = Task.CompletedTask;
        for (var i = 0; i < 4; i++) last = sender.Enqueue(Payload(i));
        await last;
        Assert.Equal(4, handler.Bodies.Count);
        Assert.Single(log.Messages(LogSeverity.Warn));
        Assert.Equal(3, log.Messages(LogSeverity.Debug).Count);
        AssertNoLeak(log, ValidUrl, "plekt.example.test");
    }

    [Fact]
    public async Task Http_Error_Status_Counts_As_Failure_And_Recovery_Rearms_Warn()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler
        {
            Respond = n => new HttpResponseMessage(n < 2 ? HttpStatusCode.InternalServerError : HttpStatusCode.OK),
            Throw = n => n == 3,
        };
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler);
        await sender.Enqueue(Payload(0));
        await sender.Enqueue(Payload(1));
        Assert.Single(log.Messages(LogSeverity.Warn));
        await sender.Enqueue(Payload(2));
        Assert.Contains("Plekt webhook delivery recovered", log.Messages(LogSeverity.Info));
        await sender.Enqueue(Payload(3));
        Assert.Equal(2, log.Messages(LogSeverity.Warn).Count);
        AssertNoLeak(log, ValidUrl, "plekt.example.test");
    }

    [Fact]
    public async Task Serialization_Failure_Never_Throws_And_Does_Not_Leak()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler();
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler);
        var payload = Payload(1);
        payload["Bad"] = new ThrowingValue();
        await sender.Enqueue(payload);
        Assert.Empty(handler.Bodies);
        Assert.Single(log.Messages(LogSeverity.Warn));
        AssertNoLeak(log, ValidUrl);
    }

    [Fact]
    public async Task Additional_Addresses_Are_Deduplicated_And_Failure_Does_Not_Block_Other_Destinations()
    {
        var log = new FakeLogger();
        var handler = new FakeHandler { Throw = n => n == 0 };
        var other = "https://plekt.example.test/u/other/api/webhook?token=other";
        using var sender = new PlektWebhookSender(log, new FakeJson(), () => ValidUrl, handler,
            () => $"abc|{other}; abc|{ValidUrl}; invalid; abc|{other}; different|https://other.example.test");
        var payload = Payload(1);
        payload["User"] = new Dictionary<string, object?> { ["Id"] = "abc" };
        await sender.Enqueue(payload);
        Assert.Equal(2, handler.Uris.Count);
        Assert.Equal(ValidUrl, handler.Uris[0].ToString());
        Assert.Equal(other, handler.Uris[1].ToString());
        AssertNoLeak(log, ValidUrl, other);
    }

    private sealed class ThrowingValue
    {
        public int Boom => throw new InvalidOperationException("nope " + ValidUrl);
    }
}
