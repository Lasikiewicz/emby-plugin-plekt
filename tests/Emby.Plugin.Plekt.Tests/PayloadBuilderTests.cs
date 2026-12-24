using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Session;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class PayloadBuilderTests
{
    private static JsonNode Json(Dictionary<string, object?> payload) => JsonNode.Parse(JsonSerializer.Serialize(payload))!;

    [Fact]
    public void PlaybackEventName_Start_And_Stop_Ignore_Progress_Event()
    {
        foreach (var pe in new ProgressEvent?[] { null, ProgressEvent.Pause, ProgressEvent.Unpause, ProgressEvent.TimeUpdate })
        {
            Assert.Equal("playback.start", PlektPayloadBuilder.PlaybackEventName(PlaybackEventKind.Start, pe));
            Assert.Equal("playback.stop", PlektPayloadBuilder.PlaybackEventName(PlaybackEventKind.Stop, pe));
        }
    }

    [Fact]
    public void PlaybackEventName_Progress_Pause() =>
        Assert.Equal("playback.pause", PlektPayloadBuilder.PlaybackEventName(PlaybackEventKind.Progress, ProgressEvent.Pause));

    [Fact]
    public void PlaybackEventName_Progress_Unpause() =>
        Assert.Equal("playback.unpause", PlektPayloadBuilder.PlaybackEventName(PlaybackEventKind.Progress, ProgressEvent.Unpause));

    [Theory]
    [InlineData(ProgressEvent.TimeUpdate)]
    [InlineData(ProgressEvent.VolumeChange)]
    [InlineData(null)]
    public void PlaybackEventName_Progress_Other_Is_Progress(ProgressEvent? pe) =>
        Assert.Equal("playback.progress", PlektPayloadBuilder.PlaybackEventName(PlaybackEventKind.Progress, pe));

    [Fact]
    public void IsThrottledProgress_Only_For_Progress()
    {
        Assert.True(PlektPayloadBuilder.IsThrottledProgress("playback.progress"));
        Assert.False(PlektPayloadBuilder.IsThrottledProgress("playback.pause"));
    }

    [Fact]
    public void UserDataEventName_TogglePlayed()
    {
        Assert.Equal("item.markplayed", PlektPayloadBuilder.UserDataEventName(UserDataSaveReason.TogglePlayed, true));
        Assert.Equal("item.markunplayed", PlektPayloadBuilder.UserDataEventName(UserDataSaveReason.TogglePlayed, false));
    }

    [Fact]
    public void UserDataEventName_Every_Other_Reason_Is_Null()
    {
        foreach (var reason in Enum.GetValues<UserDataSaveReason>())
        {
            if (reason == UserDataSaveReason.TogglePlayed) continue;
            Assert.Null(PlektPayloadBuilder.UserDataEventName(reason, true));
            Assert.Null(PlektPayloadBuilder.UserDataEventName(reason, false));
        }
    }

    [Fact]
    public void ItemId_Is_Invariant_InternalId_Not_Guid()
    {
        var movie = Samples.Movie();
        Assert.Equal("40945", PlektPayloadBuilder.ItemId(movie));
        foreach (var f in new[] { "N", "D", "B", "P", "X" })
            Assert.NotEqual(movie.Id.ToString(f), PlektPayloadBuilder.ItemId(movie));
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ar-SA");
            movie.InternalId = 1234567;
            Assert.Equal("1234567", PlektPayloadBuilder.ItemId(movie));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    [Fact]
    public void UserId_Is_32_Hex_No_Dashes()
    {
        var id = PlektPayloadBuilder.UserId(Samples.User());
        Assert.Equal("e241206adc4b40b8ab7c02aaadb82404", id);
        Assert.Equal(32, id.Length);
        Assert.DoesNotContain("-", id);
    }

    [Fact]
    public void BuildPlayback_Movie()
    {
        var movie = Samples.Movie();
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", movie, null, Samples.User(),
            Samples.Details(position: 500, runtime: 69_600_000_000), Samples.Now));

        Assert.Equal("playback.start", (string?)p["Event"]);
        Assert.Equal(typeof(PlektPayloadBuilder).Assembly.GetName().Version!.ToString(), (string?)p["PluginVersion"]);
        Assert.Equal("40945", (string?)p["Item"]!["Id"]);
        Assert.NotEqual(movie.Id.ToString("N"), (string?)p["Item"]!["Id"]);
        Assert.NotEqual(movie.Id.ToString(), (string?)p["Item"]!["Id"]);
        Assert.Equal("Movie", (string?)p["Item"]!["Type"]);
        Assert.Equal("Arrival", (string?)p["Item"]!["Name"]);
        Assert.False(((JsonObject)p["Item"]!).ContainsKey("SeriesId"));
        Assert.Equal("e241206adc4b40b8ab7c02aaadb82404", (string?)p["User"]!["Id"]);
        Assert.Equal("plekt-test", (string?)p["User"]!["Name"]);

        var s = p["Session"]!;
        Assert.Equal("sess-1", (string?)s["Id"]);
        Assert.Equal("Living Room", (string?)s["DeviceName"]);
        Assert.Equal("dev-1", (string?)s["DeviceId"]);
        Assert.Equal("Emby Web", (string?)s["Client"]);
        Assert.Equal("4.9.1", (string?)s["ApplicationVersion"]);

        var pi = p["PlaybackInfo"]!;
        Assert.Equal(500L, (long?)pi["PositionTicks"]);
        Assert.Equal("play-1", (string?)pi["PlaySessionId"]);
        Assert.Equal(69_600_000_000L, (long?)pi["MediaSource"]!["RunTimeTicks"]);
        Assert.False(((JsonObject)pi).ContainsKey("PlayedToCompletion"));
    }

    [Fact]
    public void BuildPlayback_Optional_Fields_Absent_When_Not_Given()
    {
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.stop", Samples.Movie(), null, Samples.User(),
            Samples.Details(completed: null, runtime: null), Samples.Now));
        var pi = (JsonObject)p["PlaybackInfo"]!;
        Assert.False(pi.ContainsKey("PlayedToCompletion"));
        Assert.False(pi.ContainsKey("MediaSource"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildPlayback_PlayedToCompletion_When_Given(bool value)
    {
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.stop", Samples.Movie(), null, Samples.User(),
            Samples.Details(completed: value), Samples.Now));
        Assert.Equal(value, (bool?)p["PlaybackInfo"]!["PlayedToCompletion"]);
    }

    [Fact]
    public void BuildPlayback_Episode_With_Series()
    {
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.stop", Samples.Episode(), Samples.Series(), Samples.User(),
            Samples.Details(), Samples.Now));
        var item = p["Item"]!;
        Assert.Equal("51234", (string?)item["Id"]);
        Assert.Equal("Episode", (string?)item["Type"]);
        Assert.Equal("51200", (string?)item["SeriesId"]);
        Assert.Equal("Severance", (string?)item["SeriesName"]);
        Assert.Equal(3, (int?)item["IndexNumber"]);
        Assert.Equal(1, (int?)item["ParentIndexNumber"]);
        Assert.Equal("371980", (string?)item["SeriesProviderIds"]!["Tvdb"]);
        Assert.Equal("95396", (string?)item["SeriesProviderIds"]!["Tmdb"]);
        Assert.Equal("11767183", (string?)item["ProviderIds"]!["Tvdb"]);
        Assert.False(((JsonObject)item).ContainsKey("IndexNumberEnd"));
    }

    [Fact]
    public void BuildPlayback_MultiEpisode_Includes_IndexNumberEnd_When_Present()
    {
        var ep = Samples.Episode();
        ep.IndexNumberEnd = 4;
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.stop", ep, Samples.Series(), Samples.User(),
            Samples.Details(), Samples.Now));
        var item = p["Item"]!;
        Assert.Equal(3, (int?)item["IndexNumber"]);
        Assert.Equal(4, (int?)item["IndexNumberEnd"]);
    }

    [Fact]
    public void BuildPlayback_Includes_Versioned_LibraryContext_And_ServerId_When_Provided()
    {
        var context = new LibraryContextDetails
        {
            Version = 1,
            ServerId = "emby-srv-1",
            ItemId = "40945",
            LibraryId = "3",
            LibraryIds = new[] { "3" },
            LibraryName = "Movies",
            CollectionType = "movies",
            ResolutionStatus = "resolved",
        };
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", Samples.Movie(), null, Samples.User(),
            Samples.Details(), Samples.Now, context));

        Assert.Equal("emby-srv-1", (string?)p["Server"]!["Id"]);
        var lc = p["LibraryContext"]!;
        Assert.Equal(1, (int?)lc["Version"]);
        Assert.Equal("emby-srv-1", (string?)lc["ServerId"]);
        Assert.Equal("40945", (string?)lc["ItemId"]);
        Assert.Equal("3", (string?)lc["LibraryId"]);
        Assert.Equal("Movies", (string?)lc["LibraryName"]);
        Assert.Equal("movies", (string?)lc["CollectionType"]);
        Assert.Equal("resolved", (string?)lc["ResolutionStatus"]);
    }

    [Fact]
    public void BuildUserData_Includes_Unresolved_LibraryContext_Without_Guessing()
    {
        var context = new LibraryContextDetails
        {
            Version = 1,
            ServerId = "emby-srv-1",
            ItemId = "51234",
            ResolutionStatus = "unresolved",
        };
        var p = Json(PlektPayloadBuilder.BuildUserData(
            PlektPayloadBuilder.MarkPlayedEvent,
            Samples.Episode(),
            Samples.Series(),
            Samples.User(),
            new UserItemData { Played = true },
            Samples.Now,
            context));

        var lc = p["LibraryContext"]!;
        Assert.Equal("unresolved", (string?)lc["ResolutionStatus"]);
        Assert.Null(lc["LibraryId"]);
    }

    [Fact]
    public void BuildPlayback_Episode_Without_Series_Uses_Own_SeriesId()
    {
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", Samples.Episode(), null, Samples.User(),
            Samples.Details(), Samples.Now));
        Assert.Equal("51200", (string?)p["Item"]!["SeriesId"]);
        Assert.Equal("Severance", (string?)p["Item"]!["SeriesName"]);
        Assert.Null(p["Item"]!["SeriesProviderIds"]);
    }

    [Fact]
    public void BuildPlayback_Episode_SeriesId_Zero_Is_Null()
    {
        var ep = Samples.Episode();
        ep.SeriesId = 0;
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", ep, null, Samples.User(), Samples.Details(), Samples.Now));
        Assert.True(((JsonObject)p["Item"]!).ContainsKey("SeriesId"));
        Assert.Null(p["Item"]!["SeriesId"]);
    }

    [Fact]
    public void BuildPlayback_ProviderIds_Copied_And_Blank_Dropped()
    {
        var movie = Samples.Movie();
        movie.ProviderIds["Tvdb"] = "";
        movie.ProviderIds["Zap2It"] = "   ";
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", movie, null, Samples.User(), Samples.Details(), Samples.Now));
        var ids = (JsonObject)p["Item"]!["ProviderIds"]!;
        Assert.Equal("329865", (string?)ids["Tmdb"]);
        Assert.Equal("tt2543164", (string?)ids["Imdb"]);
        Assert.False(ids.ContainsKey("Tvdb"));
        Assert.False(ids.ContainsKey("Zap2It"));
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public void BuildPlayback_Date_Is_Iso_Utc()
    {
        var local = new DateTimeOffset(2026, 10, 18, 22, 0, 0, TimeSpan.FromHours(2));
        var p = Json(PlektPayloadBuilder.BuildPlayback("playback.start", Samples.Movie(), null, Samples.User(), Samples.Details(), local));
        Assert.Equal("2026-10-18T20:00:00.0000000Z", (string?)p["Date"]);
    }

    [Fact]
    public void BuildUserData_Carries_UserData_Without_Session_Or_PlaybackInfo()
    {
        var data = new UserItemData
        {
            Played = true,
            PlaybackPositionTicks = 0,
            LastPlayedDate = new DateTimeOffset(2026, 10, 18, 22, 15, 0, TimeSpan.FromHours(2)),
        };
        var dict = PlektPayloadBuilder.BuildUserData("item.markplayed", Samples.Movie(), null, Samples.User(), data, Samples.Now);
        var p = Json(dict);
        Assert.Equal("item.markplayed", (string?)p["Event"]);
        Assert.Equal("0.1.3.0", (string?)p["PluginVersion"]);
        Assert.False(((JsonObject)p).ContainsKey("Session"));
        Assert.False(((JsonObject)p).ContainsKey("PlaybackInfo"));
        var ud = p["Item"]!["UserData"]!;
        Assert.True((bool?)ud["Played"]);
        Assert.Equal(0L, (long?)ud["PlaybackPositionTicks"]);
        var last = (string?)ud["LastPlayedDate"];
        Assert.Equal("2026-10-18T20:15:00.0000000Z", last);
        Assert.EndsWith("Z", last);
    }

    [Fact]
    public void BuildUserData_Null_LastPlayedDate_Is_Null()
    {
        var data = new UserItemData { Played = false, LastPlayedDate = null };
        var p = Json(PlektPayloadBuilder.BuildUserData("item.markunplayed", Samples.Movie(), null, Samples.User(), data, Samples.Now));
        Assert.Null(p["Item"]!["UserData"]!["LastPlayedDate"]);
        Assert.False((bool?)p["Item"]!["UserData"]!["Played"]);
    }
}
