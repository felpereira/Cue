using Cue.Domain;

namespace Cue.Tests.Domain;

public class MeetingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void StartMarksActive()
    {
        var meeting = new Meeting(Guid.NewGuid());

        meeting.Start(Now);

        Assert.Equal(MeetingStatus.Active, meeting.Status);
        Assert.Equal(Now, meeting.StartedAt);
    }

    [Fact]
    public void EndMarksEnded()
    {
        var meeting = new Meeting(Guid.NewGuid());
        meeting.Start(Now);

        meeting.End(Now.AddMinutes(30));

        Assert.Equal(MeetingStatus.Ended, meeting.Status);
        Assert.Equal(Now.AddMinutes(30), meeting.EndedAt);
    }

    [Fact]
    public void StartTwiceThrows()
    {
        var meeting = new Meeting(Guid.NewGuid());
        meeting.Start(Now);

        Assert.Throws<InvalidOperationException>(() => meeting.Start(Now.AddMinutes(1)));
    }

    [Fact]
    public void EndBeforeStartThrows()
    {
        var meeting = new Meeting(Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => meeting.End(Now));
    }
}
