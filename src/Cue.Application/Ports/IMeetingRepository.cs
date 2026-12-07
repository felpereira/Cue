using Cue.Domain;

namespace Cue.Application.Ports;

public interface IMeetingRepository
{
    Task SaveMeetingAsync(Meeting meeting, CancellationToken cancellationToken);

    Task AppendSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken);

    /// <summary>Replaces the text of a stored segment (same meeting, source and offset) and marks it improved.</summary>
    Task UpdateSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken);

    Task AppendQuestionAsync(SuggestedQuestion question, CancellationToken cancellationToken);

    Task AppendAnswerAsync(QuestionAnswer answer, CancellationToken cancellationToken);

    Task SaveSummaryAsync(Guid meetingId, MeetingSummary summary, string? filePath, CancellationToken cancellationToken);

    Task<IReadOnlyList<TranscriptSegment>> ListSegmentsAsync(Guid meetingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SuggestedQuestion>> ListQuestionsAsync(Guid meetingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<QuestionAnswer>> ListAnswersAsync(Guid meetingId, CancellationToken cancellationToken);
}
