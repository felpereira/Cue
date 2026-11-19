namespace Cue.Domain;

public enum MeetingStatus
{
    Idle,
    Active,
    Ended,
}

public sealed class Meeting
{
    public Meeting(Guid id)
    {
        Id = id;
    }

    public Guid Id { get; }
    public MeetingStatus Status { get; private set; } = MeetingStatus.Idle;
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }

    public void Start(DateTimeOffset now)
    {
        if (Status != MeetingStatus.Idle)
        {
            throw new InvalidOperationException($"Cannot start a meeting in status {Status}.");
        }

        StartedAt = now;
        Status = MeetingStatus.Active;
    }

    public void End(DateTimeOffset now)
    {
        if (Status != MeetingStatus.Active)
        {
            throw new InvalidOperationException($"Cannot end a meeting in status {Status}.");
        }

        EndedAt = now;
        Status = MeetingStatus.Ended;
    }
}
