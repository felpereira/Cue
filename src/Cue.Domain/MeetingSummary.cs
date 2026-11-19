namespace Cue.Domain;

public sealed record MeetingSummary(string Markdown, DateTimeOffset GeneratedAt, bool IsFallback);
