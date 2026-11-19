using Cue.Application.Audio;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

public interface ISummaryGenerator
{
    Task GenerateAsync(Meeting meeting, CancellationToken cancellationToken);
}

/// <summary>Owns one capture session: start, stop and the degradation rules in between.</summary>
public sealed class MeetingSession : IAsyncDisposable
{
    private readonly IReadOnlyList<IAudioCaptureSource> sources;
    private readonly ITranscriber transcriber;
    private readonly IMeetingRepository repository;
    private readonly ISummaryGenerator summaryGenerator;
    private readonly INotifier notifier;
    private readonly ICaptureIndicator indicator;
    private readonly IClock clock;
    private readonly ILogger<MeetingSession> logger;
    private readonly ILogger<TranscriptionPipeline> pipelineLogger;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<RunningSource> running = new();

    private Meeting? meeting;
    private CancellationTokenSource? sessionCancellation;
    private TranscriptionPipeline? pipeline;

    public MeetingSession(
        IReadOnlyList<IAudioCaptureSource> sources,
        ITranscriber transcriber,
        IMeetingRepository repository,
        ISummaryGenerator summaryGenerator,
        INotifier notifier,
        ICaptureIndicator indicator,
        IClock clock,
        ILogger<MeetingSession> logger,
        ILogger<TranscriptionPipeline> pipelineLogger)
    {
        this.sources = sources;
        this.transcriber = transcriber;
        this.repository = repository;
        this.summaryGenerator = summaryGenerator;
        this.notifier = notifier;
        this.indicator = indicator;
        this.clock = clock;
        this.logger = logger;
        this.pipelineLogger = pipelineLogger;
    }

    public bool IsActive => meeting is { Status: MeetingStatus.Active };

    public Meeting? Current => meeting;

    /// <summary>Cancelled as soon as the session starts closing, so background work can stop before the summary reads the data.</summary>
    public CancellationToken SessionToken => sessionCancellation?.Token ?? CancellationToken.None;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (IsActive)
            {
                logger.LogInformation("Start ignored: a session is already active.");
                return;
            }

            if (!transcriber.IsAvailable)
            {
                logger.LogError("Transcription model is missing; capture not started.");
                notifier.Notify("Cue", "Modelo de transcrição ausente");
                return;
            }

            await OpenSessionAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsActive || meeting is null)
            {
                return;
            }

            await CloseSessionAsync(meeting, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        gate.Dispose();
    }

    private async Task OpenSessionAsync(CancellationToken cancellationToken)
    {
        var newMeeting = new Meeting(Guid.NewGuid());
        newMeeting.Start(clock.UtcNow);
        await repository.SaveMeetingAsync(newMeeting, cancellationToken);

        var newPipeline = new TranscriptionPipeline(newMeeting.Id, transcriber, repository, pipelineLogger);
        newPipeline.Start();

        foreach (var source in sources)
        {
            TryStartSource(source, newPipeline, newMeeting.StartedAt ?? clock.UtcNow);
        }

        if (running.Count == 0)
        {
            logger.LogError("No audio source could be started; session discarded.");
            await newPipeline.CompleteAsync();
            newMeeting.End(clock.UtcNow);
            await repository.SaveMeetingAsync(newMeeting, cancellationToken);
            return;
        }

        meeting = newMeeting;
        pipeline = newPipeline;
        sessionCancellation = new CancellationTokenSource();
        indicator.SetActive(true);
    }

    private void TryStartSource(IAudioCaptureSource source, TranscriptionPipeline target, DateTimeOffset startedAt)
    {
        var segmenter = new UtteranceSegmenter();
        var handlers = new RunningSource(source, segmenter, target, clock, startedAt);
        try
        {
            source.PcmAvailable += handlers.OnPcm;
            source.Failed += OnSourceFailed;
            source.Start();
            running.Add(handlers);
        }
        catch (Exception exception)
        {
            source.PcmAvailable -= handlers.OnPcm;
            source.Failed -= OnSourceFailed;
            logger.LogError(exception, "Audio source {Source} failed to start.", source.Source);
        }
    }

    private void OnSourceFailed(Exception exception) =>
        logger.LogError(exception, "Audio source failed during capture.");

    private async Task CloseSessionAsync(Meeting closing, CancellationToken cancellationToken)
    {
        sessionCancellation?.Cancel();
        foreach (var item in running)
        {
            item.Stop(OnSourceFailed, logger);
        }

        running.Clear();
        indicator.SetActive(false);

        if (pipeline is not null)
        {
            await pipeline.CompleteAsync();
        }

        try
        {
            closing.End(clock.UtcNow);
            await repository.SaveMeetingAsync(closing, cancellationToken);

            var segments = await repository.ListSegmentsAsync(closing.Id, cancellationToken);
            if (segments.Count == 0)
            {
                logger.LogInformation("Meeting {MeetingId} ended with sessão vazia; summary skipped.", closing.Id);
                return;
            }

            await summaryGenerator.GenerateAsync(closing, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Closing meeting {MeetingId} failed after the capture stopped.", closing.Id);
        }
    }

    private sealed class RunningSource
    {
        private readonly IAudioCaptureSource source;
        private readonly UtteranceSegmenter segmenter;
        private readonly TranscriptionPipeline target;

        private readonly IClock clock;
        private readonly DateTimeOffset startedAt;

        public RunningSource(
            IAudioCaptureSource source,
            UtteranceSegmenter segmenter,
            TranscriptionPipeline target,
            IClock clock,
            DateTimeOffset startedAt)
        {
            this.source = source;
            this.segmenter = segmenter;
            this.target = target;
            this.clock = clock;
            this.startedAt = startedAt;
        }

        public void OnPcm(ReadOnlyMemory<short> pcm)
        {
            foreach (var utterance in segmenter.Push(pcm, clock.UtcNow - startedAt))
            {
                target.Enqueue(source.Source, utterance);
            }
        }

        public void Stop(Action<Exception> failureHandler, ILogger logger)
        {
            try
            {
                source.Stop();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Audio source {Source} failed to stop.", source.Source);
            }

            source.PcmAvailable -= OnPcm;
            source.Failed -= failureHandler;
            foreach (var utterance in segmenter.Flush())
            {
                target.Enqueue(source.Source, utterance);
            }
        }
    }
}
