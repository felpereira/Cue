namespace Cue.Domain;

public sealed record TranscriptSegment
{
    public TranscriptSegment(Guid meetingId, AudioSource source, TimeSpan startOffset, string text, bool isImproved = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Segment text must not be empty.", nameof(text));
        }

        MeetingId = meetingId;
        Source = source;
        StartOffset = startOffset;
        Text = text.Trim();
        IsImproved = isImproved;
    }

    public Guid MeetingId { get; }
    public AudioSource Source { get; }
    public TimeSpan StartOffset { get; }
    public string Text { get; }

    /// <summary>True when the LLM fixed the writing; only improved segments feed the question suggestions.</summary>
    public bool IsImproved { get; }
}
