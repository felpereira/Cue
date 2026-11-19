namespace Cue.Application.Ports;

public interface IImprovementFlush
{
    /// <summary>
    /// Improves the utterance still waiting for a following one and returns when every pending improvement of the
    /// meeting is done. Does nothing for a meeting that is not the current one.
    /// </summary>
    Task FlushAsync(Guid meetingId, CancellationToken cancellationToken);
}
