using Emby.Plugin.Plekt;
using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class PauseStateTests
{
    private const string Key = "sess|29838|user";

    [Fact]
    public void Repeated_Unpause_After_The_First_Becomes_Progress()
    {
        // Emby's automatic progress reports repeat the last event name every second.
        var throttle = new ProgressThrottle();
        Assert.Equal("playback.start", PlektPayloadBuilder.ResolvePauseState("playback.start", Key, throttle));
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle));
        Assert.Equal("playback.unpause", PlektPayloadBuilder.ResolvePauseState("playback.unpause", Key, throttle));
        Assert.Equal("playback.progress", PlektPayloadBuilder.ResolvePauseState("playback.unpause", Key, throttle));
        Assert.Equal("playback.progress", PlektPayloadBuilder.ResolvePauseState("playback.unpause", Key, throttle));
    }

    [Fact]
    public void Repeated_Pause_After_The_First_Becomes_Progress()
    {
        var throttle = new ProgressThrottle();
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle));
        Assert.Equal("playback.progress", PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle));
        Assert.Equal("playback.unpause", PlektPayloadBuilder.ResolvePauseState("playback.unpause", Key, throttle));
    }

    [Fact]
    public void Unpause_Without_A_Pause_Is_Progress()
    {
        var throttle = new ProgressThrottle();
        Assert.Equal("playback.progress", PlektPayloadBuilder.ResolvePauseState("playback.unpause", Key, throttle));
    }

    [Fact]
    public void Start_And_Forget_Reset_The_Paused_State()
    {
        var throttle = new ProgressThrottle();
        PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle);
        PlektPayloadBuilder.ResolvePauseState("playback.start", Key, throttle);
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle));
        throttle.Forget(Key);
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", Key, throttle));
    }

    [Fact]
    public void Stop_And_Progress_Pass_Through()
    {
        var throttle = new ProgressThrottle();
        Assert.Equal("playback.stop", PlektPayloadBuilder.ResolvePauseState("playback.stop", Key, throttle));
        Assert.Equal("playback.progress", PlektPayloadBuilder.ResolvePauseState("playback.progress", Key, throttle));
    }

    [Fact]
    public void Keys_Track_Pause_State_Independently()
    {
        var throttle = new ProgressThrottle();
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", "a", throttle));
        Assert.Equal("playback.pause", PlektPayloadBuilder.ResolvePauseState("playback.pause", "b", throttle));
    }
}
