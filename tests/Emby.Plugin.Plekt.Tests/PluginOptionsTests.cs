using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class PluginOptionsTests
{
    private const string UserA = "fcfb73f8653346258c70fb224824253e";
    private const string UserB = "0a1b2c3d4e5f60718293a4b5c6d7e8f9";

    [Fact]
    public void Builds_Routing_List_From_Complete_Rows_Only()
    {
        var options = new PluginOptions
        {
            AdditionalUser1 = UserA,
            AdditionalWebhookUrl1 = " https://plekt.example/u/a/api/webhook?token=a ",
            AdditionalUser2 = UserB,
            AdditionalWebhookUrl2 = "",
            AdditionalUser4 = UserB,
            AdditionalWebhookUrl4 = "https://plekt.example/u/b/api/webhook?token=b",
        };

        Assert.Equal(
            $"{UserA}|https://plekt.example/u/a/api/webhook?token=a;{UserB}|https://plekt.example/u/b/api/webhook?token=b",
            options.BuildAdditionalWebhookUrls());
        Assert.Equal(string.Empty, new PluginOptions().BuildAdditionalWebhookUrls());
    }

    [Theory]
    [InlineData("", "", true)]
    [InlineData(UserA, "https://plekt.example/api/webhook?token=a", true)]
    [InlineData(UserA, "http://192.168.1.2:5056/api/webhook?token=a", true)]
    [InlineData("", "https://plekt.example/api/webhook?token=a", false)]
    [InlineData(UserA, "", false)]
    [InlineData(UserA, "plekt.example/api/webhook", false)]
    [InlineData(UserA, "ftp://plekt.example/api/webhook", false)]
    [InlineData(UserA, "https://plekt.example/api/webhook?token=a;b", false)]
    public void Validates_Additional_Rows(string user, string url, bool valid)
    {
        Assert.Equal(valid, PluginOptions.ValidateAdditionalRow(2, user, url) is null);
    }
}
