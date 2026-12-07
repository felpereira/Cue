using System.Threading.Channels;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>
/// Improves utterances one step behind the arrival: utterance N is improved when N+1 exists, using the improved N-1
/// and the raw N+1 as context. Utterances of both sources share one order, the order they were transcribed.
/// A single worker keeps that order.
/// </summary>
public sealed class ImprovementChain
{
    private readonly SegmentImprover improver;
    private readonly IMeetingRepository repository;
    private readonly SessionFeed? feed;
    private readonly ILogger logger;
    private readonly Channel<Command> commands = Channel.CreateUnbounded<Command>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly Task worker;
    private readonly QuestionMode? questionMode;

    private TranscriptSegment? pending;
    private string? previousText;

    public ImprovementChain(
        SegmentImprover improver, IMeetingRepository repository, SessionFeed? feed, ILogger logger, QuestionMode? questionMode = null)
    {
        this.improver = improver;
        this.repository = repository;
        this.feed = feed;
        this.logger = logger;
        this.questionMode = questionMode;
        worker = Task.Run(RunAsync);
    }

    /// <summary>Hands over a segment already persisted with its raw text. In question mode it stays raw.</summary>
    public void Add(TranscriptSegment raw)
    {
        if (questionMode is not { IsOn: true })
        {
            commands.Writer.TryWrite(new Command(raw, null));
        }
    }

    /// <summary>Improves the waiting utterance without a following one and waits for the queue to drain.</summary>
    public Task FlushAsync(CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return commands.Writer.TryWrite(new Command(null, done))
            ? done.Task.WaitAsync(cancellationToken)
            : Task.CompletedTask;
    }

    public async Task CompleteAsync()
    {
        await FlushAsync(CancellationToken.None);
        commands.Writer.TryComplete();
        await worker;
    }

    private async Task RunAsync()
    {
        await foreach (var command in commands.Reader.ReadAllAsync())
        {
            try
            {
                if (command.Segment is { } incoming)
                {
                    var waiting = pending;
                    pending = incoming;
                    if (waiting is not null)
                    {
                        await ImproveAsync(waiting, incoming.Text);
                    }
                }
                else
                {
                    var waiting = pending;
                    pending = null;
                    if (waiting is not null)
                    {
                        await ImproveAsync(waiting, null);
                    }
                }
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Improving an utterance failed; the raw text is kept.");
            }
            finally
            {
                command.Flushed?.TrySetResult();
            }
        }
    }

    private async Task ImproveAsync(TranscriptSegment raw, string? next)
    {
        var interrupt = questionMode?.BackgroundToken ?? CancellationToken.None;
        string? improved = null;
        if (questionMode is not { IsOn: true })
        {
            try
            {
                improved = await improver.ImproveAsync(raw.Text, previousText, next, interrupt);
            }
            catch (OperationCanceledException) when (interrupt.IsCancellationRequested)
            {
                // Question mode turned on: the model is needed for the answers.
            }
        }

        if (improved is null)
        {
            previousText = raw.Text;
            return;
        }

        previousText = improved;
        var updated = new TranscriptSegment(raw.MeetingId, raw.Source, raw.StartOffset, improved, isImproved: true);
        await repository.UpdateSegmentAsync(updated, CancellationToken.None);
        feed?.PublishSegmentImproved(updated);
    }

    private sealed record Command(TranscriptSegment? Segment, TaskCompletionSource? Flushed);
}
