using System.Text.Json;
using MediaBrowser.Controller.Entities;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class SampleExportTests
{
    [Fact]
    public void Export_Parser_Samples_When_Env_Var_Set()
    {
        var dir = Environment.GetEnvironmentVariable("PLEKT_SAMPLES_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);

        var movie = Samples.Movie();
        var series = Samples.Series();
        var episode = Samples.Episode();
        var user = Samples.User();
        var now = Samples.Now;
        var runtime = Samples.MovieRuntime;
        var at89 = runtime * 89 / 100;
        var at91 = runtime * 91 / 100;
        const long epRuntime = 30_000_000_000;
        var played = new UserItemData { Played = true, PlaybackPositionTicks = 0, LastPlayedDate = new DateTimeOffset(2026, 10, 18, 20, 15, 0, TimeSpan.Zero) };
        var unplayed = new UserItemData { Played = false, PlaybackPositionTicks = 0, LastPlayedDate = null };

        Dictionary<string, object?> MoviePlayback(string name, long pos, bool? done) =>
            PlektPayloadBuilder.BuildPlayback(name, movie, null, user, Samples.Details(pos, done, runtime), now);

        var files = new Dictionary<string, Dictionary<string, object?>>
        {
            ["movie-start.json"] = MoviePlayback("playback.start", 0, null),
            ["movie-pause.json"] = MoviePlayback("playback.pause", runtime / 4, null),
            ["movie-unpause.json"] = MoviePlayback("playback.unpause", runtime / 4, null),
            ["movie-progress.json"] = MoviePlayback("playback.progress", runtime / 3, null),
            ["movie-stop-89.json"] = MoviePlayback("playback.stop", at89, false),
            ["movie-stop-91.json"] = MoviePlayback("playback.stop", at91, false),
            ["episode-start.json"] = PlektPayloadBuilder.BuildPlayback("playback.start", episode, series, user, Samples.Details(0, null, epRuntime), now),
            ["episode-stop-91.json"] = PlektPayloadBuilder.BuildPlayback("playback.stop", episode, series, user, Samples.Details(epRuntime * 91 / 100, false, epRuntime), now),
            ["movie-markplayed.json"] = PlektPayloadBuilder.BuildUserData("item.markplayed", movie, null, user, played, now),
            ["movie-markunplayed.json"] = PlektPayloadBuilder.BuildUserData("item.markunplayed", movie, null, user, unplayed, now),
            ["episode-markplayed.json"] = PlektPayloadBuilder.BuildUserData("item.markplayed", episode, series, user, played, now),
        };

        var options = new JsonSerializerOptions { WriteIndented = true };
        foreach (var (file, payload) in files)
            File.WriteAllText(Path.Combine(dir, file), JsonSerializer.Serialize(payload, options));
    }
}
