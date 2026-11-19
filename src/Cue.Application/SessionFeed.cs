using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>In-memory channel from the code that persists data to the live window. It keeps no text.</summary>
public sealed class SessionFeed
{
    private readonly ILogger<SessionFeed>? logger;
    private readonly object gate = new();

    public SessionFeed(ILogger<SessionFeed>? logger = null) => this.logger = logger;

    public event Action<TranscriptSegment>? SegmentAdded;

    public event Action<TranscriptSegment>? SegmentImproved;

    public event Action<SuggestedQuestion>? QuestionAdded;

    public event Action<CaptureStatus>? StatusChanged;

    /// <summary>The last published status, so a window opened later knows where the capture stands.</summary>
    public CaptureStatus Status { get; private set; } = CaptureStatus.Stopped;

    public void PublishSegment(TranscriptSegment segment) => Raise(SegmentAdded, segment);

    public void PublishSegmentImproved(TranscriptSegment segment) => Raise(SegmentImproved, segment);

    public void PublishQuestion(SuggestedQuestion question) => Raise(QuestionAdded, question);

    public void PublishStatus(CaptureStatus status) => UpdateStatus(_ => status);

    public void PublishWarning(string warning) => UpdateStatus(current => current with { Warning = warning });

    /// <summary>Builds the next status from the current one under a lock, so concurrent updates never overwrite each other.</summary>
    public void UpdateStatus(Func<CaptureStatus, CaptureStatus> update)
    {
        CaptureStatus next;
        lock (gate)
        {
            next = update(Status);
            Status = next;
        }

        Raise(StatusChanged, next);
    }

    private void Raise<T>(Action<T>? handlers, T value)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<T>>())
        {
            try
            {
                handler(value);
            }
            catch (Exception exception)
            {
                logger?.LogError(exception, "A live feed subscriber failed; capture is not affected.");
            }
        }
    }
}
