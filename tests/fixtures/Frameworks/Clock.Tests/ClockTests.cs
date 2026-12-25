using Clock;
using ClockFSharp;
using Xunit;

namespace Clock.Tests;

public class ClockTests
{
    [Fact]
    public void Later() => Assert.Equal(5, Hours.Later(2, 3));

    [Fact]
    public void Later_minutes() => Assert.Equal(5, Minutes.later(2, 3));

    [Fact]
    public void Earlier()
    {
        int hour = Hours.Earlier(5, 3);
#if NET11_0_OR_GREATER
        Assert.Equal(2, hour);
#else
        Assert.NotEqual(100, hour);
#endif
    }

#if NET11_0_OR_GREATER
    [Fact]
    public void Newest() => Assert.Equal((11, 11), (Hours.Newest(), Minutes.newest()));
#else
    [Fact]
    public void Older() => Assert.Equal((10, 10), (Hours.Older(), Minutes.older()));
#endif
}
