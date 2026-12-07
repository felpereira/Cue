namespace Cue.Domain;

/// <summary>An answer written in question mode: where it belongs in the meeting, what was asked and the text to read.</summary>
public sealed record QuestionAnswer(Guid MeetingId, TimeSpan Offset, string Question, string Text);
