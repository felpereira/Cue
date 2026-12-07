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
public sealed class MeetingSession : IAsyncDisposable, IImprovementFlush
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
    private readonly SessionFeed? feed;
    private readonly ILlmHealthCheck? llmCheck;
    private readonly SegmentImprover? improver;
    private readonly IReadOnlyList<IReadinessCheck> readinessChecks;
    private readonly object statusLock = new();
    private readonly HashSet<AudioSource> activeSources = new();
    private readonly HashSet<AudioSource> failedSources = new();
    private readonly QuestionMode? questionMode;
    private readonly QuestionResponder? responder;

    private Meeting? meeting;
    private CancellationTokenSource? sessionCancellation;
    private TranscriptionPipeline? pipeline;
    private ImprovementChain? chain;

    public MeetingSession(
        IReadOnlyList<IAudioCaptureSource> sources,
        ITranscriber transcriber,
        IMeetingRepository repository,
        ISummaryGenerator summaryGenerator,
        INotifier notifier,
        ICaptureIndicator indicator,
        IClock clock,
        ILogger<MeetingSession> logger,
        ILogger<TranscriptionPipeline> pipelineLogger,
        SessionFeed? feed = null,
        ILlmHealthCheck? llmCheck = null,
        SegmentImprover? improver = null,
        IReadOnlyList<IReadinessCheck>? readinessChecks = null,
        QuestionMode? questionMode = null,
        QuestionResponder? responder = null)
    {
        this.questionMode = questionMode;
        this.responder = responder;
        this.readinessChecks = readinessChecks ?? [];
        this.improver = improver;
        this.feed = feed;
        this.llmCheck = llmCheck;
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

    /// <summary>Starts the capture. Returns the problems that kept it from starting; an empty list means it started.</summary>
    public async Task<IReadOnlyList<string>> StartAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (IsActive)
            {
                logger.LogInformation("Start ignored: a session is already active.");
                return [];
            }

            if (!transcriber.IsAvailable)
            {
                logger.LogError("Transcription model is missing; capture not started.");
                notifier.Notify("Cue", "Modelo de transcrição ausente");
                feed?.PublishStatus(CaptureStatus.ModelMissing);
                return ["Modelo de transcrição ausente"];
            }

            var problems = await CheckReadinessAsync(cancellationToken);
            if (problems.Count > 0)
            {
                logger.LogError("Capture not started: {Problems}.", string.Join("; ", problems));
                notifier.Notify("Cue", "Captura não iniciada: " + string.Join("; ", problems));
                feed?.PublishStatus(CaptureStatus.NotReady(problems));
                return problems;
            }

            await OpenSessionAsync(cancellationToken);
            return IsActive ? [] : ["Nenhuma origem de áudio pôde ser iniciada"];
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

    public async Task FlushAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        var current = chain;
        if (current is not null && meeting?.Id == meetingId)
        {
            await current.FlushAsync(cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        gate.Dispose();
    }

    /// <summary>Runs every check before the capture opens. Any problem keeps the capture from starting.</summary>
    private async Task<IReadOnlyList<string>> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        foreach (var check in readinessChecks)
        {
            problems.AddRange(await RunAsync(() => check.CheckAsync(cancellationToken), "A readiness check", cancellationToken));
        }

        if (llmCheck is not null)
        {
            var llmProblem = await CheckLlmAsync(cancellationToken);
            if (llmProblem is not null)
            {
                problems.Add(llmProblem);
            }
        }

        return problems;
    }

    private async Task<IReadOnlyList<string>> RunAsync(
        Func<Task<IReadOnlyList<string>>> check, string name, CancellationToken cancellationToken)
    {
        try
        {
            return await check();
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "{Check} failed unexpectedly.", name);
            return ["Não foi possível verificar o ambiente"];
        }
    }

    private async Task<string?> CheckLlmAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            return await llmCheck!.CheckAsync(timeout.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The LLM check failed unexpectedly.");
            return "Não foi possível testar o Ollama";
        }
    }

    private async Task OpenSessionAsync(CancellationToken cancellationToken)
    {
        var newMeeting = new Meeting(Guid.NewGuid());
        newMeeting.Start(clock.UtcNow);
        await repository.SaveMeetingAsync(newMeeting, cancellationToken);

        var newChain = improver is null ? null : new ImprovementChain(improver, repository, feed, pipelineLogger, questionMode);
        var newPipeline = new TranscriptionPipeline(
            newMeeting.Id, transcriber, repository, pipelineLogger, feed, newChain,
            responder is null ? null : responder.WaitUntilQuietAsync);
        newPipeline.Start();
        responder?.Begin(newMeeting.Id, newMeeting.StartedAt ?? clock.UtcNow);

        lock (statusLock)
        {
            activeSources.Clear();
            failedSources.Clear();
        }

        foreach (var source in sources)
        {
            TryStartSource(source, newPipeline, newMeeting.StartedAt ?? clock.UtcNow);
        }

        if (running.Count == 0)
        {
            logger.LogError("No audio source could be started; session discarded.");
            await EndQuestionsAsync();
            await newPipeline.CompleteAsync();
            questionMode?.TurnOff();
            newMeeting.End(clock.UtcNow);
            await repository.SaveMeetingAsync(newMeeting, cancellationToken);
            PublishStopped(withFailedSources: true);
            return;
        }

        meeting = newMeeting;
        pipeline = newPipeline;
        chain = newChain;
        sessionCancellation = new CancellationTokenSource();
        indicator.SetActive(true);
        PublishCapturing(newMeeting.StartedAt, opening: true);
    }

    private void TryStartSource(IAudioCaptureSource source, TranscriptionPipeline target, DateTimeOffset startedAt)
    {
        var segmenter = new UtteranceSegmenter();
        Action<Exception> failureHandler = exception => OnSourceFailed(source.Source, exception);
        var handlers = new RunningSource(source, segmenter, target, clock, startedAt, failureHandler, feed, responder);
        try
        {
            source.PcmAvailable += handlers.OnPcm;
            source.Failed += failureHandler;
            source.Start();
            running.Add(handlers);
            lock (statusLock)
            {
                activeSources.Add(source.Source);
            }
        }
        catch (Exception exception)
        {
            source.PcmAvailable -= handlers.OnPcm;
            source.Failed -= failureHandler;
            logger.LogError(exception, "Audio source {Source} failed to start.", source.Source);
            lock (statusLock)
            {
                failedSources.Add(source.Source);
            }
        }
    }

    private void OnSourceFailed(AudioSource source, Exception exception)
    {
        logger.LogError(exception, "Audio source {Source} failed during capture.", source);
        lock (statusLock)
        {
            activeSources.Remove(source);
            failedSources.Add(source);
        }

        PublishCapturing(meeting?.StartedAt, opening: false);
    }

    /// <summary>
    /// A failure reaching this after the session stopped finds a state other than Capturing and changes nothing,
    /// so it cannot bring the window back to "Capturando".
    /// </summary>
    private void PublishCapturing(DateTimeOffset? startedAt, bool opening)
    {
        feed?.UpdateStatus(current =>
        {
            if (!opening && current.State != CaptureState.Capturing)
            {
                return current;
            }

            lock (statusLock)
            {
                return new CaptureStatus(
                    CaptureState.Capturing,
                    activeSources.ToHashSet(),
                    failedSources.ToHashSet(),
                    opening ? null : current.Warning,
                    startedAt);
            }
        });
    }

    private void PublishStopped(bool withFailedSources)
    {
        feed?.UpdateStatus(_ =>
        {
            lock (statusLock)
            {
                return withFailedSources
                    ? CaptureStatus.Stopped with { FailedSources = failedSources.ToHashSet() }
                    : CaptureStatus.Stopped;
            }
        });
    }

    private async Task CloseSessionAsync(Meeting closing, CancellationToken cancellationToken)
    {
        sessionCancellation?.Cancel();
        foreach (var item in running)
        {
            item.Stop(logger);
        }

        running.Clear();
        indicator.SetActive(false);
        PublishStopped(withFailedSources: false);

        await EndQuestionsAsync();
        if (pipeline is not null)
        {
            await pipeline.CompleteAsync();
        }

        chain = null;
        // Only now, so the last utterances use the fast model and the summary has the language model to itself.
        questionMode?.TurnOff();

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

    private async Task EndQuestionsAsync()
    {
        if (responder is null)
        {
            return;
        }

        try
        {
            await responder.EndAsync();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Question mode failed to finish; the capture closes anyway.");
        }
    }

    private sealed class RunningSource
    {
        private readonly IAudioCaptureSource source;
        private readonly UtteranceSegmenter segmenter;
        private readonly TranscriptionPipeline target;

        private readonly IClock clock;
        private readonly DateTimeOffset startedAt;
        private readonly Action<Exception> failureHandler;
        private readonly SessionFeed? feed;
        private readonly QuestionResponder? responder;
        private bool answering;

        public RunningSource(
            IAudioCaptureSource source,
            UtteranceSegmenter segmenter,
            TranscriptionPipeline target,
            IClock clock,
            DateTimeOffset startedAt,
            Action<Exception> failureHandler,
            SessionFeed? feed,
            QuestionResponder? responder)
        {
            this.responder = responder;
            this.feed = feed;
            this.source = source;
            this.segmenter = segmenter;
            this.target = target;
            this.clock = clock;
            this.startedAt = startedAt;
            this.failureHandler = failureHandler;
        }

        public void OnPcm(ReadOnlyMemory<short> pcm)
        {
            if (UtteranceSegmenter.HasSound(pcm.Span))
            {
                feed?.NoteSound(source.Source);
            }

            var elapsed = clock.UtcNow - startedAt;
            if (responder is { IsListening: true })
            {
                responder.Push(source.Source, pcm, elapsed);

                // The computer sound is transcribed by the question mode alone, never twice.
                if (source.Source == AudioSource.System)
                {
                    if (!answering)
                    {
                        answering = true;
                        Enqueue(segmenter.Flush());
                    }

                    return;
                }
            }
            else
            {
                answering = false;
            }

            Enqueue(segmenter.Push(pcm, elapsed));
        }

        private void Enqueue(IReadOnlyList<Utterance> utterances)
        {
            foreach (var utterance in utterances)
            {
                target.Enqueue(source.Source, utterance);
            }
        }

        public void Stop(ILogger logger)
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
