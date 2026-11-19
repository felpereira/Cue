namespace Cue.Domain;

public sealed record SuggestedQuestion(Guid MeetingId, string Text, DateTimeOffset ShownAt);
