using Cue.Domain;

namespace Cue.Tests.Domain;

public class SuggestionIntervalTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(10)]
    public void AcceptsFiveToTen(int minutes)
    {
        var interval = SuggestionInterval.FromMinutes(minutes);

        Assert.Equal(TimeSpan.FromMinutes(minutes), interval.Value);
        Assert.False(interval.WasCorrected);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(11)]
    public void OutOfRangeFallsBackToSeven(int minutes)
    {
        var interval = SuggestionInterval.FromMinutes(minutes);

        Assert.Equal(TimeSpan.FromMinutes(7), interval.Value);
        Assert.True(interval.WasCorrected);
    }
}
