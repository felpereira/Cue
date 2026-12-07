using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Cue.Application.Audio;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

public enum AnswerState
{
    Off,
    Preparing,
    Ready,
    Listening,
    Answering,
    Unavailable,
}

/// <summary>
/// What the answer window shows. The answer stays until a new one starts to arrive. <paramref name="Basis"/> tells what
/// of the participant's own file the answer to this question uses, so it can be checked while reading.
/// </summary>
public sealed record AnswerSnapshot(AnswerState State, string Question, string Answer, string Basis = "")
{
    public static AnswerSnapshot Off { get; } = new(AnswerState.Off, string.Empty, string.Empty);
}

/// <summary>
/// Question mode: transcribes the question as it is spoken and writes the answer at each pause, starting over when
/// the question goes on. The logs carry only durations, never what was said.
/// </summary>
public sealed class QuestionResponder
{
    private static readonly TimeSpan MinVoicedForAnswer = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan MinVoicedForShortQuestion = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan MaxMicrophoneWait = TimeSpan.FromSeconds(5);

    private readonly QuestionMode mode;
    private readonly ITranscriber transcriber;
    private readonly IStreamingLlmClient llm;
    private readonly IMeetingRepository repository;
    private readonly IClock clock;
    private readonly ILogger<QuestionResponder> logger;
    private readonly SessionFeed? feed;
    private readonly IPromptProvider? prompts;
    private readonly bool runWorker;
    private readonly IProfileSource? profiles;
    private readonly ConcurrentQueue<Delivery> inbox = new();
    private readonly object sync = new();

    private Capture? capture;
    private Turn? turn;
    private Draft? draft;
    private Exchange? previous;
    private TaskCompletionSource? busy;
    private CancellationTokenSource? priming;

    /// <param name="runWorker">False only in tests, which call <see cref="ProcessPendingAsync"/> themselves.</param>
    public QuestionResponder(
        QuestionMode mode,
        ITranscriber transcriber,
        IStreamingLlmClient llm,
        IMeetingRepository repository,
        IClock clock,
        ILogger<QuestionResponder> logger,
        SessionFeed? feed = null,
        IPromptProvider? prompts = null,
        bool runWorker = true,
        IProfileSource? profiles = null)
    {
        this.profiles = profiles;
        this.mode = mode;
        this.transcriber = transcriber;
        this.llm = llm;
        this.repository = repository;
        this.clock = clock;
        this.logger = logger;
        this.feed = feed;
        this.prompts = prompts;
        this.runWorker = runWorker;
        mode.Changed += OnModeChanged;
    }

    public event Action<AnswerSnapshot>? Updated;

    public AnswerSnapshot Current { get; private set; } = AnswerSnapshot.Off;

    /// <summary>True while a capture is running with the mode on: the computer sound comes here.</summary>
    public bool IsListening => capture is not null && mode.IsOn;

    public void Begin(Guid meetingId, DateTimeOffset startedAt)
    {
        var started = new Capture(meetingId, startedAt);
        inbox.Clear();
        turn = null;
        previous = null;
        capture = started;
        if (runWorker)
        {
            started.Worker = Task.Run(() => RunAsync(started));
        }
    }

    /// <summary>Called from the audio threads; it only queues.</summary>
    public void Push(AudioSource source, ReadOnlyMemory<short> pcm, TimeSpan at)
    {
        if (capture is not null)
        {
            inbox.Enqueue(new Delivery(source, pcm.ToArray(), at));
        }
    }

    public async Task ProcessPendingAsync()
    {
        if (capture is not { } current)
        {
            return;
        }

        if (!mode.IsOn)
        {
            inbox.Clear();
            await FlushAsync(current);
            return;
        }

        await DrainAsync(current);
        foreach (var item in current.Detector.Tick(clock.UtcNow - current.StartedAt))
        {
            await HandleAsync(current, item);
        }
    }

    /// <summary>Waits until the answer being written is complete or dropped.</summary>
    public Task WaitForAnswerAsync()
    {
        lock (sync)
        {
            return draft?.Work ?? Task.CompletedTask;
        }
    }

    /// <summary>Lets the microphone transcription wait while a question is being heard, so the question comes first.</summary>
    public async Task WaitUntilQuietAsync(CancellationToken cancellationToken)
    {
        Task? wait;
        lock (sync)
        {
            wait = busy?.Task;
        }

        if (wait is not null)
        {
            // The limit keeps a sound that never pauses (a video, music) from holding the microphone forever.
            await Task.WhenAny(wait, Task.Delay(MaxMicrophoneWait, cancellationToken));
        }
    }

    /// <summary>Stores what is left of the question before the capture closes.</summary>
    public async Task EndAsync()
    {
        if (capture is not { } current)
        {
            return;
        }

        current.Stopping.Cancel();
        await current.Worker;
        if (mode.IsOn)
        {
            await DrainAsync(current, answer: false);
        }

        await FlushAsync(current);
        capture = null;
        previous = null;
        inbox.Clear();
    }

    private async Task RunAsync(Capture current)
    {
        using var timer = new PeriodicTimer(PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(current.Stopping.Token))
            {
                try
                {
                    await ProcessPendingAsync();
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Question mode failed to process the audio.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The capture is closing.
        }
    }

    private async Task DrainAsync(Capture current, bool answer = true)
    {
        while (inbox.TryDequeue(out var delivery))
        {
            var events = delivery.Source == AudioSource.System
                ? current.Detector.PushSystem(delivery.Samples, delivery.At)
                : current.Detector.PushMicrophone(delivery.Samples, delivery.At);
            foreach (var item in events)
            {
                await HandleAsync(current, item, answer);
            }
        }
    }

    private async Task FlushAsync(Capture current)
    {
        foreach (var item in current.Detector.Flush())
        {
            await HandleAsync(current, item, answer: false);
        }

        await DropDraftAsync();
        SetQuiet();
    }

    private async Task HandleAsync(Capture current, TurnEvent item, bool answer = true)
    {
        switch (item.Kind)
        {
            case TurnEventKind.SpeechStarted:
                SetBusy();
                CancelPriming();
                if (turn is null)
                {
                    turn = new Turn();
                }
                else
                {
                    // The same question goes on: the draft in progress answers only part of it. A finished answer
                    // stays, so an "ok" after it does not rewrite what is being read.
                    lock (sync)
                    {
                        if (draft?.Turn == turn && !draft.Completed)
                        {
                            draft.Cancel.Cancel();
                        }
                    }
                }

                Publish(snapshot => snapshot with { State = AnswerState.Listening });
                break;

            case TurnEventKind.Piece when turn is not null:
                await TranscribeAsync(current, turn, item);
                break;

            case TurnEventKind.Paused when turn is not null:
                await TranscribeAsync(current, turn, item);
                SetQuiet();
                if (answer)
                {
                    await AnswerAsync(current, turn, item);
                }

                break;

            case TurnEventKind.Closed when turn is not null:
                var closing = turn;
                turn = null;
                SetQuiet();
                await CloseAsync(current, closing);
                break;
        }
    }

    private async Task TranscribeAsync(Capture current, Turn heard, TurnEvent item)
    {
        if (item.Samples.Length == 0)
        {
            return;
        }

        try
        {
            var watch = Stopwatch.StartNew();
            var text = (await transcriber.TranscribeAsync(item.Samples, CancellationToken.None)).Trim();
            logger.LogInformation(
                "Question audio of {AudioSeconds:F1}s transcribed in {Milliseconds} ms.",
                item.Samples.Length / 16000.0,
                watch.ElapsedMilliseconds);
            if (text.Length == 0 || TranscriptionNoise.IsNoise(text))
            {
                return;
            }

            heard.Add(text, item.Offset);
            var segment = new TranscriptSegment(current.MeetingId, AudioSource.System, item.Offset, text);
            await repository.AppendSegmentAsync(segment, CancellationToken.None);
            feed?.PublishSegment(segment);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to transcribe or persist part of a question.");
            feed?.PublishWarning("Falha ao transcrever System");
        }
    }

    private async Task AnswerAsync(Capture current, Turn heard, TurnEvent pause)
    {
        var question = heard.Question;
        var worthIt = question.Length > 0
            && (pause.Voiced >= MinVoicedForAnswer
                || (pause.Voiced >= MinVoicedForShortQuestion
                    && (question.EndsWith('?') || ProfileMatcher.StartsLikeAQuestion(question))));
        Draft? replaced;
        lock (sync)
        {
            if (!worthIt)
            {
                var writing = draft is { Completed: false, Failed: false } && !draft.Cancel.IsCancellationRequested;
                Publish(snapshot => snapshot with { State = writing ? AnswerState.Answering : AnswerState.Ready });
                return;
            }

            if (draft is { Failed: false } same && same.Turn == heard && same.Question == question
                && !same.Cancel.IsCancellationRequested)
            {
                Publish(snapshot => snapshot with { State = same.Completed ? AnswerState.Ready : AnswerState.Answering });
                return;
            }

            replaced = draft;
            replaced?.Cancel.Cancel();
        }

        // An earlier question whose answer was still being written keeps what it has.
        if (replaced is not null && replaced.Turn != heard && replaced.Turn.IsClosed)
        {
            await SaveAsync(current, replaced);
        }

        var profile = profiles?.Read();
        var found = ProfileMatcher.Find(profile, question);
        var followUp = ProfileMatcher.IsFollowUp(question);

        lock (sync)
        {
            // "E como foi isso?" is still about the lines of the question before.
            var material = found.Kind == MaterialKind.Nothing && followUp && previous is { Material.Kind: MaterialKind.Resume } about
                ? about.Material
                : found;

            // The last exchange goes only with a question that depends on it: otherwise the model copies its claims.
            (string, string)? history = followUp && previous is { } last ? (last.Question, last.Answer) : null;
            var next = new Draft(heard, question, history, material, Basis(profile, question, material), pause.LastVoice);
            draft = next;
            if (material.Kind == MaterialKind.ReadyAnswer)
            {
                next.Answer = material.Text;
                next.Completed = true;
                LogFirstWords(current, next);
                Publish(_ => new AnswerSnapshot(AnswerState.Ready, question, next.Answer, next.Basis));
                return;
            }

            Publish(snapshot => snapshot with { State = AnswerState.Answering, Question = question, Basis = next.Basis });
            next.Work = Task.Run(() => WriteAsync(current, next));
        }
    }

    private static string Basis(PersonalProfile? profile, string question, AnswerMaterial material) => material.Kind switch
    {
        MaterialKind.ReadyAnswer => "Resposta pronta que você escreveu.",
        MaterialKind.Resume => "Do seu currículo:\n" + material.Text,
        MaterialKind.SkillList => $"No seu currículo isso só aparece em lista ({material.Text}). A resposta não diz como você usou.",
        _ => profile is { Resume.Length: > 0 } && !ProfileMatcher.IsAboutAConcept(question)
            ? "Nada sobre isso no seu currículo."
            : string.Empty,
    };

    private void LogFirstWords(Capture current, Draft writing) =>
        logger.LogInformation(
            "First words of an answer {Milliseconds:F0} ms after the question paused ({Material}).",
            (clock.UtcNow - current.StartedAt - writing.PausedAt).TotalMilliseconds,
            writing.Material.Kind);

    private async Task WriteAsync(Capture current, Draft writing)
    {
        var text = new StringBuilder();
        try
        {
            var message = AnswerMessage.For(writing.Question, writing.Material, writing.History);
            var pieces = llm.StreamAsync(SystemPrompt(), message, writing.Cancel.Token);
            await foreach (var piece in pieces)
            {
                lock (sync)
                {
                    if (writing.Cancel.IsCancellationRequested)
                    {
                        return;
                    }

                    if (text.Length == 0)
                    {
                        LogFirstWords(current, writing);
                    }

                    text.Append(piece);
                    writing.Answer = text.ToString().Trim();
                    Publish(_ => new AnswerSnapshot(AnswerState.Answering, writing.Question, writing.Answer, writing.Basis));
                }
            }

            bool closed;
            lock (sync)
            {
                if (writing.Cancel.IsCancellationRequested)
                {
                    return;
                }

                writing.Completed = true;
                closed = writing.Turn.IsClosed;
                Publish(snapshot => snapshot with { State = AnswerState.Ready });
            }

            if (closed)
            {
                await SaveAsync(current, writing);
                Prime();
            }
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer draft, or the mode stopped.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The answer could not be written.");
            lock (sync)
            {
                writing.Failed = true;
                Publish(snapshot => snapshot with { State = AnswerState.Unavailable });
            }
        }
    }

    private async Task CloseAsync(Capture current, Turn closing)
    {
        Draft? finished;
        lock (sync)
        {
            closing.IsClosed = true;
            finished = draft is { Completed: true } && draft.Turn == closing ? draft : null;
        }

        if (finished is not null)
        {
            await SaveAsync(current, finished);
            Prime();
        }
    }

    /// <summary>Cancels the draft being written; what a closed question already has is kept.</summary>
    private async Task DropDraftAsync()
    {
        Draft? dropped;
        lock (sync)
        {
            dropped = draft;
            dropped?.Cancel.Cancel();
            draft = null;
        }

        CancelPriming();
        if (dropped is { Turn.IsClosed: true } && capture is { } current)
        {
            await SaveAsync(current, dropped);
        }
    }

    private async Task SaveAsync(Capture current, Draft answered)
    {
        QuestionAnswer answer;
        lock (sync)
        {
            if (answered.Saved || answered.Answer.Length == 0)
            {
                return;
            }

            answered.Saved = true;
            previous = new Exchange(answered.Question, answered.Answer, answered.Material);
            answer = new QuestionAnswer(current.MeetingId, answered.Turn.LastOffset, answered.Question, answered.Answer);
        }

        try
        {
            await repository.AppendAnswerAsync(answer, CancellationToken.None);
            feed?.PublishAnswer(answer);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to persist an answer.");
        }
    }

    private void OnModeChanged(bool isOn)
    {
        if (isOn)
        {
            lock (sync)
            {
                previous = null;
            }

            Publish(_ => new AnswerSnapshot(AnswerState.Preparing, string.Empty, string.Empty));
            _ = Task.Run(PrepareAsync);
            return;
        }

        lock (sync)
        {
            draft?.Cancel.Cancel();
        }

        CancelPriming();
        SetQuiet();
        Publish(_ => AnswerSnapshot.Off);
    }

    /// <summary>Loads both models and reads the prompt ahead of the first question.</summary>
    private async Task PrepareAsync()
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var warmTranscriber = transcriber.TranscribeAsync(new short[16000], CancellationToken.None);
            await llm.PrimeAsync(SystemPrompt(), AnswerMessage.ReadAhead(null), CancellationToken.None);
            await warmTranscriber;
            logger.LogInformation("Question mode ready in {Milliseconds} ms.", watch.ElapsedMilliseconds);
            Publish(snapshot => snapshot.State == AnswerState.Preparing ? snapshot with { State = AnswerState.Ready } : snapshot);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Question mode could not prepare the models.");
            Publish(snapshot => snapshot.State == AnswerState.Preparing ? snapshot with { State = AnswerState.Unavailable } : snapshot);
        }
    }

    /// <summary>While the participant answers, reads the last exchange so a follow-up question starts without delay.</summary>
    private void Prime()
    {
        if (!mode.IsOn)
        {
            return;
        }

        var cancel = new CancellationTokenSource();
        string prefix;
        lock (sync)
        {
            priming?.Cancel();
            priming = cancel;
            prefix = AnswerMessage.ReadAhead(previous is { } last ? (last.Question, last.Answer) : null);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await llm.PrimeAsync(SystemPrompt(), prefix, cancel.Token);
            }
            catch (OperationCanceledException)
            {
                // A new question arrived first.
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "The prompt could not be read ahead.");
            }
        });
    }

    private void CancelPriming()
    {
        lock (sync)
        {
            priming?.Cancel();
            priming = null;
        }
    }

    private string SystemPrompt() => prompts?.Get(PromptKind.Answer) ?? PromptDefaults.For(PromptKind.Answer);

    private void SetBusy()
    {
        lock (sync)
        {
            busy ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    private void SetQuiet()
    {
        lock (sync)
        {
            busy?.TrySetResult();
            busy = null;
        }
    }

    /// <summary>Raised under the lock so the window receives the states in order. Subscribers must not block.</summary>
    private void Publish(Func<AnswerSnapshot, AnswerSnapshot> change)
    {
        lock (sync)
        {
            Current = change(Current);
            try
            {
                Updated?.Invoke(Current);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The answer window failed to update.");
            }
        }
    }

    private sealed record Delivery(AudioSource Source, short[] Samples, TimeSpan At);

    private sealed class Capture(Guid meetingId, DateTimeOffset startedAt)
    {
        public Guid MeetingId { get; } = meetingId;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public QuestionTurnDetector Detector { get; } = new();
        public CancellationTokenSource Stopping { get; } = new();
        public Task Worker { get; set; } = Task.CompletedTask;
    }

    private sealed class Turn
    {
        private readonly List<string> parts = new();

        public string Question => string.Join(' ', parts);

        /// <summary>Where the last transcribed part starts: the answer goes right after it in the transcript.</summary>
        public TimeSpan LastOffset { get; private set; }

        public bool IsClosed { get; set; }

        public void Add(string text, TimeSpan offset)
        {
            parts.Add(text);
            LastOffset = offset;
        }
    }

    private sealed record Exchange(string Question, string Answer, AnswerMaterial Material);

    private sealed class Draft(
        Turn turn, string question, (string, string)? history, AnswerMaterial material, string basis, TimeSpan pausedAt)
    {
        public Turn Turn { get; } = turn;
        public string Question { get; } = question;
        public (string, string)? History { get; } = history;
        public AnswerMaterial Material { get; } = material;
        public string Basis { get; } = basis;
        public TimeSpan PausedAt { get; } = pausedAt;
        public CancellationTokenSource Cancel { get; } = new();
        public string Answer { get; set; } = string.Empty;
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public bool Saved { get; set; }
        public Task Work { get; set; } = Task.CompletedTask;
    }
}
