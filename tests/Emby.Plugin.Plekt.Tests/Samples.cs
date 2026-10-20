using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;

namespace Emby.Plugin.Plekt.Tests;

internal static class Samples
{
    public const long MovieRuntime = 69_600_000_000;
    public static readonly DateTimeOffset Now = new(2026, 10, 18, 20, 0, 0, TimeSpan.Zero);

    public static Movie Movie() => new()
    {
        InternalId = 40945,
        Id = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Name = "Arrival",
        RunTimeTicks = MovieRuntime,
        ProductionYear = 2016,
        ProviderIds = new ProviderIdDictionary { ["Tmdb"] = "329865", ["Imdb"] = "tt2543164" },
    };

    public static Series Series() => new()
    {
        InternalId = 51200,
        Id = Guid.Parse("66666666-7777-8888-9999-000000000000"),
        Name = "Severance",
        ProviderIds = new ProviderIdDictionary { ["Tvdb"] = "371980", ["Tmdb"] = "95396" },
    };

    public static Episode Episode() => new()
    {
        InternalId = 51234,
        Id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"),
        SeriesId = 51200,
        SeriesName = "Severance",
        IndexNumber = 3,
        ParentIndexNumber = 1,
        Name = "In Perpetuity",
        RunTimeTicks = 30_000_000_000,
        ProviderIds = new ProviderIdDictionary { ["Tvdb"] = "11767183" },
    };

    public static User User() => new() { Id = Guid.Parse("e241206a-dc4b-40b8-ab7c-02aaadb82404"), Name = "plekt-test" };

    public static PlaybackDetails Details(long? position = 1000, bool? completed = null, long? runtime = null) => new()
    {
        PositionTicks = position,
        PlayedToCompletion = completed,
        PlaySessionId = "play-1",
        MediaSourceRunTimeTicks = runtime,
        SessionId = "sess-1",
        DeviceName = "Living Room",
        DeviceId = "dev-1",
        Client = "Emby Web",
        ApplicationVersion = "4.9.1",
    };
}
