using Xunit;

namespace Emby.Plugin.Plekt.Tests;

public class ThrottleTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 18, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_True_Second_Within_30s_False_After_30s_True()
    {
        var t = new ProgressThrottle();
        Assert.True(t.ShouldSend("a", T0));
        Assert.False(t.ShouldSend("a", T0.AddSeconds(1)));
        Assert.False(t.ShouldSend("a", T0.AddSeconds(29.9)));
        Assert.True(t.ShouldSend("a", T0.AddSeconds(30)));
        Assert.False(t.ShouldSend("a", T0.AddSeconds(31)));
    }

    [Fact]
    public void Keys_Are_Independent()
    {
        var t = new ProgressThrottle();
        Assert.True(t.ShouldSend("a", T0));
        Assert.True(t.ShouldSend("b", T0));
        Assert.False(t.ShouldSend("a", T0.AddSeconds(1)));
        Assert.False(t.ShouldSend("b", T0.AddSeconds(1)));
    }

    [Fact]
    public void Forget_Resets_Key()
    {
        var t = new ProgressThrottle();
        Assert.True(t.ShouldSend("a", T0));
        Assert.True(t.ShouldSend("b", T0));
        t.Forget("a");
        Assert.True(t.ShouldSend("a", T0.AddSeconds(1)));
        Assert.False(t.ShouldSend("b", T0.AddSeconds(1)));
    }

    [Fact]
    public void Key_Combines_Parts()
    {
        Assert.Equal("s|1|u", ProgressThrottle.Key("s", "1", "u"));
        Assert.NotEqual(ProgressThrottle.Key("s", "1", "u"), ProgressThrottle.Key("s", "2", "u"));
    }

    [Fact]
    public void Many_Keys_Do_Not_Break_Pruning()
    {
        var t = new ProgressThrottle();
        for (var i = 0; i < 600; i++) Assert.True(t.ShouldSend("k" + i, T0));
        Assert.True(t.ShouldSend("late", T0.AddHours(2)));
        Assert.True(t.ShouldSend("k1", T0.AddHours(2)));
    }
}
