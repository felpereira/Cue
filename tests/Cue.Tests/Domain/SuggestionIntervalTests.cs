using Cue.Domain;

namespace Cue.Tests.Domain;

public class SuggestionIntervalTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(420)]
    [InlineData(600)]
    public void AcceptsThirtySecondsToTenMinutes(int seconds)
    {
        var interval = SuggestionInterval.FromSeconds(seconds);

        Assert.Equal(TimeSpan.FromSeconds(seconds), interval.Value);
        Assert.False(interval.WasCorrected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(29)]
    [InlineData(601)]
    public void OutOfRangeFallsBackToSeven(int seconds)
    {
        var interval = SuggestionInterval.FromSeconds(seconds);

        Assert.Equal(TimeSpan.FromMinutes(7), interval.Value);
        Assert.True(interval.WasCorrected);
    }
}
