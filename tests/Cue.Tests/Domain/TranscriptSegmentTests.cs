using Cue.Domain;

namespace Cue.Tests.Domain;

public class TranscriptSegmentTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyTextRejected(string text)
    {
        Assert.Throws<ArgumentException>(() =>
            new TranscriptSegment(Guid.NewGuid(), AudioSource.Me, TimeSpan.Zero, text));
    }

    [Fact]
    public void ValidTextIsTrimmedAndKeepsSourceAndOffset()
    {
        var meetingId = Guid.NewGuid();

        var segment = new TranscriptSegment(meetingId, AudioSource.System, TimeSpan.FromSeconds(42), "  olá mundo ");

        Assert.Equal("olá mundo", segment.Text);
        Assert.Equal(AudioSource.System, segment.Source);
        Assert.Equal(TimeSpan.FromSeconds(42), segment.StartOffset);
        Assert.Equal(meetingId, segment.MeetingId);
    }
}
