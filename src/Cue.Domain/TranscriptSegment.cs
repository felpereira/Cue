namespace Cue.Domain;

public sealed record TranscriptSegment
{
    public TranscriptSegment(Guid meetingId, AudioSource source, TimeSpan startOffset, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Segment text must not be empty.", nameof(text));
        }

        MeetingId = meetingId;
        Source = source;
        StartOffset = startOffset;
        Text = text.Trim();
    }

    public Guid MeetingId { get; }
    public AudioSource Source { get; }
    public TimeSpan StartOffset { get; }
    public string Text { get; }
}
