using Cue.Application;

namespace Cue.Tests.Application;

public class TranscriptDisplayTests
{
    [Theory]
    [InlineData("Both", TranscriptDisplayMode.Both)]
    [InlineData("ImprovedOnly", TranscriptDisplayMode.ImprovedOnly)]
    [InlineData("improvedonly", TranscriptDisplayMode.ImprovedOnly)]
    [InlineData("  BOTH ", TranscriptDisplayMode.Both)]
    public void ParsesTheTwoModesIgnoringCase(string value, TranscriptDisplayMode expected)
    {
        Assert.Equal(expected, TranscriptDisplay.Parse(value, out var isInvalid));
        Assert.False(isInvalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptySettingIsBothWithoutAWarning(string? value)
    {
        Assert.Equal(TranscriptDisplayMode.Both, TranscriptDisplay.Parse(value, out var isInvalid));
        Assert.False(isInvalid);
    }

    [Theory]
    [InlineData("OnlyOriginal")]
    [InlineData("7")]
    public void AnUnknownValueFallsBackToBothAndIsReported(string value)
    {
        Assert.Equal(TranscriptDisplayMode.Both, TranscriptDisplay.Parse(value, out var isInvalid));
        Assert.True(isInvalid);
    }
}
