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

    /// <summary>The other side spoke, but nothing in it asks for an answer.</summary>
    Waiting,
}

/// <summary>
/// What the answer window shows. The answer stays until a new one starts to arrive. <paramref name="Basis"/> tells what
/// of the participant's own file the answer to this question uses, or what to do when there is nothing, so it can be
/// checked while reading. <paramref name="Heard"/> is the end of what the other side said, and
/// <paramref name="Stale"/> says the answer shown belongs to an earlier question.
/// </summary>
public sealed record AnswerSnapshot(
    AnswerState State, string Question, string Answer, string Basis = "", string Heard = "", bool Stale = false)
{
    public static AnswerSnapshot Off { get; } = new(AnswerState.Off, string.Empty, string.Empty);
}

/// <summary>
/// Question mode: transcribes what the other side says, finds the question in it and writes the answer, starting over
/// when the question goes on. The logs carry only counts and durations, never what was said.
/// </summary>
public sealed class QuestionResponder
{
    /// <summary>
    /// A question that does not end with a question mark waits this long in silence before it is answered: a pause to
    /// think is not the end of it, and an answer started too early is thrown away while the Whisper still needs the CPU.
    /// </summary>
    private static readonly TimeSpan ConfirmAfter = TimeSpan.FromMilliseconds(900);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan MaxMicrophoneWait = TimeSpan.FromSeconds(5);
    private const int HeardCharacters = 160;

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
    private Turn? lastTurn;
    private Pending? pending;
    private Draft? draft;
    private Exchange? previous;
    private TaskCompletionSource? busy;
    private CancellationTokenSource? priming;
    private int forced;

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
        lastTurn = null;
        pending = null;
        previous = null;
        Interlocked.Exchange(ref forced, 0);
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

    /// <summary>
    /// The participant asks for an answer to the last thing heard, because nothing in it looked like a question. Safe
    /// to call from any thread: the worker picks it up at the next tick.
    /// </summary>
    public void AnswerNow() => Interlocked.Exchange(ref forced, 1);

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

        await StartDueAsync(current);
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
        lastTurn = null;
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

        pending = null;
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
                pending = null;
                if (turn is null)
                {
                    turn = lastTurn = new Turn();
                    Publish(snapshot => snapshot with { State = AnswerState.Listening, Heard = string.Empty });
                    break;
                }

                // The same question goes on: the draft in progress answers only part of it. A finished answer
                // stays, so an "ok" after it does not rewrite what is being read.
                lock (sync)
                {
                    var unfinished = draft?.Turn == turn && !draft.Completed;
                    if (unfinished)
                    {
                        draft!.Cancel.Cancel();
                    }

                    Publish(snapshot => snapshot with
                    {
                        State = AnswerState.Listening,
                        Stale = snapshot.Stale || (unfinished && snapshot.Answer.Length > 0),
                    });
                }

                break;

            case TurnEventKind.Piece when turn is not null:
                await TranscribeAsync(current, turn, item);
                break;

            case TurnEventKind.Paused when turn is not null:
                await TranscribeAsync(current, turn, item);
                SetQuiet();
                if (answer)
                {
                    await ConsiderAsync(current, turn, item);
                }

                break;

            case TurnEventKind.Closed when turn is not null:
                var closing = turn;
                turn = null;
                pending = null;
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
            var text = TranscriptionNoise.StripAnnotations(
                await transcriber.TranscribeAsync(item.Samples, heard.Text, CancellationToken.None));
            logger.LogInformation(
                "Question audio of {AudioSeconds:F1}s transcribed in {Milliseconds} ms.",
                item.Samples.Length / 16000.0,
                watch.ElapsedMilliseconds);
            if (text.Length < 2 || TranscriptionNoise.IsNoise(text))
            {
                return;
            }

            heard.Add(text, item.Offset);
            var ending = Ending(heard.Text);
            Publish(snapshot => snapshot with { Heard = ending });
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

    /// <summary>The speaker paused: looks for a question in what was heard and answers it, or waits to be sure it is over.</summary>
    private async Task ConsiderAsync(Capture current, Turn heard, TurnEvent pause)
    {
        var focus = QuestionFocus.Find(heard.Text);
        logger.LogInformation(
            "Question gate: {Decision} ({HeardWords} words heard, {QuestionWords} in the question, {Signal}).",
            !focus.HasQuestion ? "Skip" : focus.EndsWithMark ? "Answer" : "Confirm",
            CountWords(heard.Text),
            CountWords(focus.Question),
            focus.Signal);

        if (!focus.HasQuestion)
        {
            pending = null;
            lock (sync)
            {
                // What is being written, or already on screen, stays: only an empty window says nothing was asked.
                var writing = draft is { Completed: false, Failed: false } && !draft.Cancel.IsCancellationRequested;
                Publish(snapshot => snapshot with
                {
                    State = writing ? AnswerState.Answering
                        : snapshot.Answer.Length > 0 || snapshot.Basis.Length > 0 ? AnswerState.Ready : AnswerState.Waiting,
                });
            }

            return;
        }

        if (focus.EndsWithMark)
        {
            pending = null;
            await AnswerAsync(current, heard, focus, pause.LastVoice);
            return;
        }

        lock (sync)
        {
            if (Covering(heard, focus.Question) is { } covering)
            {
                // What came after the answered question is only a comment: the answer being read stays as it is.
                pending = null;
                Publish(snapshot => snapshot with { State = covering.Completed ? AnswerState.Ready : AnswerState.Answering });
                return;
            }

            pending = new Pending(heard, focus, pause.LastVoice);
            Publish(snapshot => snapshot with
            {
                Question = focus.Question,
                Stale = snapshot.Answer.Length > 0 && snapshot.Question != focus.Question,
            });
        }
    }

    /// <summary>Starts the answers that were waiting for a silence to be sure, and the one the participant asked for.</summary>
    private async Task StartDueAsync(Capture current)
    {
        if (Interlocked.Exchange(ref forced, 0) == 1 && (turn ?? lastTurn) is { Text.Length: > 0 } asked)
        {
            pending = null;
            var focus = new FocusedQuestion(QuestionSignal.Forced, QuestionFocus.Tail(asked.Text), string.Empty, true);
            await AnswerAsync(current, asked, focus, clock.UtcNow - current.StartedAt, force: true);
            return;
        }

        if (pending is { } due && clock.UtcNow - current.StartedAt - due.LastVoice >= ConfirmAfter)
        {
            pending = null;
            await AnswerAsync(current, due.Turn, due.Focus, due.LastVoice);
        }
    }

    private async Task AnswerAsync(Capture current, Turn heard, FocusedQuestion focus, TimeSpan pausedAt, bool force = false)
    {
        var question = focus.Question;
        Draft? replaced;
        lock (sync)
        {
            // The same question that is being written, or already written (or held back): nothing to start over.
            if (!force && Covering(heard, question) is { } same)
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
            var plan = AnswerPlanner.Plan(profile, question, material);

            // The last exchange and what was said before go only with a question that depends on them: otherwise the
            // model copies their claims.
            (string, string)? history = followUp && previous is { } last ? (last.Question, last.Answer) : null;
            var next = new Draft(heard, question, history, followUp ? focus.Before : string.Empty, material, plan, pausedAt);
            draft = next;
            if (plan.Source != AnswerSource.Model)
            {
                // Written by the participant, or only a hint: nothing to wait for.
                next.Answer = plan.Source == AnswerSource.Ready ? plan.Text : string.Empty;
                next.Completed = true;
                LogFirstWords(current, next);
                LogDraft(next, "Completed");
                Publish(snapshot => snapshot with
                {
                    State = AnswerState.Ready,
                    Question = question,
                    Answer = next.Answer,
                    Basis = plan.Basis,
                    Stale = false,
                });
                return;
            }

            Publish(snapshot => snapshot with
            {
                State = AnswerState.Answering,
                Question = question,
                Basis = plan.Basis,
                Stale = snapshot.Answer.Length > 0,
            });
            next.Work = Task.Run(() => WriteAsync(current, next));
        }
    }

    /// <summary>
    /// The draft that already answers this question: the same one being written, written or held back, or a finished
    /// one that only lacks what was said after the question. A new question mark, or a new sentence that asks, is not a
    /// comment: the participant may be reading the answer aloud, and it must not change for a remark. Called under the lock.
    /// </summary>
    private Draft? Covering(Turn heard, string question)
    {
        if (draft is not { Failed: false } same || same.Turn != heard)
        {
            return null;
        }

        if (same.Question == question)
        {
            return !same.Cancel.IsCancellationRequested || same.Held ? same : null;
        }

        var finished = same.Completed && (same.Held || !same.Cancel.IsCancellationRequested);
        if (!finished || question.Length <= same.Question.Length || !question.StartsWith(same.Question, StringComparison.Ordinal))
        {
            return null;
        }

        var added = question[same.Question.Length..];
        return added.Contains('?') || QuestionFocus.Find(added).HasQuestion ? null : same;
    }

    private void LogFirstWords(Capture current, Draft writing) =>
        logger.LogInformation(
            "First words of an answer {Milliseconds:F0} ms after the question paused ({Material}).",
            (clock.UtcNow - current.StartedAt - writing.PausedAt).TotalMilliseconds,
            writing.Material.Kind);

    /// <summary>Each draft says how it ended once, so the logs show how many answers are written and thrown away.</summary>
    private void LogDraft(Draft writing, string outcome)
    {
        if (writing.Logged)
        {
            return;
        }

        writing.Logged = true;
        logger.LogInformation(
            "Draft {Outcome} after {Milliseconds} ms ({Material}).",
            outcome,
            writing.Watch.ElapsedMilliseconds,
            writing.Material.Kind);
    }

    private async Task WriteAsync(Capture current, Draft writing)
    {
        var text = new StringBuilder();
        var started = false;
        try
        {
            var message = AnswerMessage.For(writing.Question, writing.Plan, writing.History, writing.Before);
            var pieces = llm.StreamAsync(SystemPrompt(), message, writing.Cancel.Token);
            await foreach (var piece in pieces)
            {
                lock (sync)
                {
                    if (writing.Cancel.IsCancellationRequested)
                    {
                        LogDraft(writing, "Cancelled");
                        return;
                    }

                    text.Append(piece);
                    var soFar = text.ToString();
                    if (AnswerGuard.Check(soFar, writing.Plan.Style) is var violation and not Violation.None)
                    {
                        Hold(writing, violation);
                        return;
                    }

                    // The first words wait until there are enough of them to be checked.
                    var shown = soFar[..AnswerGuard.Releasable(soFar)].Trim();
                    if (shown.Length == 0)
                    {
                        continue;
                    }

                    if (!started)
                    {
                        started = true;
                        LogFirstWords(current, writing);
                    }

                    writing.Answer = shown;
                    Publish(snapshot => new AnswerSnapshot(
                        AnswerState.Answering, writing.Question, shown, writing.Plan.Basis, snapshot.Heard));
                }
            }

            bool closed;
            lock (sync)
            {
                if (writing.Cancel.IsCancellationRequested)
                {
                    LogDraft(writing, "Cancelled");
                    return;
                }

                var final = text.ToString().Trim();
                if (AnswerGuard.Check(final, writing.Plan.Style) is var violation and not Violation.None)
                {
                    Hold(writing, violation);
                    return;
                }

                if (!started && final.Length > 0)
                {
                    LogFirstWords(current, writing);
                }

                writing.Answer = final;
                writing.Completed = true;
                closed = writing.Turn.IsClosed;
                LogDraft(writing, "Completed");
                Publish(snapshot => new AnswerSnapshot(
                    AnswerState.Ready, writing.Question, final, writing.Plan.Basis, snapshot.Heard));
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
            lock (sync)
            {
                LogDraft(writing, "Cancelled");
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The answer could not be written.");
            lock (sync)
            {
                writing.Failed = true;
                LogDraft(writing, "Failed");
                Publish(snapshot => snapshot with { State = AnswerState.Unavailable });
            }
        }
    }

    /// <summary>
    /// The answer claimed something about the participant that no file says, or talked about the question: it is
    /// dropped, and the window shows what to do instead. Called under the lock.
    /// </summary>
    private void Hold(Draft writing, Violation violation)
    {
        writing.Held = true;
        writing.Completed = true;
        writing.Answer = string.Empty;
        writing.Cancel.Cancel();
        LogDraft(writing, "Held");
        logger.LogWarning("An answer was held back ({Violation}).", violation);

        // With a hint or lines of the resume the window already says what to do; without them it says why there is no answer.
        var basis = writing.Plan.Style != AnswerStyle.Generic
            ? writing.Plan.Basis
            : violation == Violation.Experience
                ? "Resposta descartada: falava de uma experiência sua que não está no currículo."
                : "Resposta descartada: comentava a pergunta em vez de responder.";
        Publish(snapshot => snapshot with { State = AnswerState.Ready, Answer = string.Empty, Basis = basis, Stale = false });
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
        QuestionAnswer? answer = null;
        lock (sync)
        {
            // An answer held back is not stored, but its question is kept: "e por que você escolheria ele?" needs it.
            if (answered.Saved || (answered.Answer.Length == 0 && !answered.Held))
            {
                return;
            }

            answered.Saved = true;
            previous = new Exchange(answered.Question, answered.Answer, answered.Material);
            if (answered.Answer.Length > 0)
            {
                answer = new QuestionAnswer(current.MeetingId, answered.Turn.LastOffset, answered.Question, answered.Answer);
            }
        }

        if (answer is null)
        {
            return;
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

    /// <summary>The style the participant can edit, then the rules that never change.</summary>
    private string SystemPrompt() =>
        (prompts?.Get(PromptKind.Answer) ?? PromptDefaults.For(PromptKind.Answer)) + "\n\n" + AnswerMessage.Rules;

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

    private static int CountWords(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The end of what was heard, from a word start: the window has room for a line or two.</summary>
    private static string Ending(string text)
    {
        if (text.Length <= HeardCharacters)
        {
            return text;
        }

        var cut = text.Length - HeardCharacters;
        var space = text.IndexOf(' ', cut);
        return "…" + (space < 0 ? text[cut..] : text[(space + 1)..]);
    }

    private sealed record Delivery(AudioSource Source, short[] Samples, TimeSpan At);

    private sealed record Pending(Turn Turn, FocusedQuestion Focus, TimeSpan LastVoice);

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

        /// <summary>Everything the other side said in this turn, in the order it was transcribed.</summary>
        public string Text => string.Join(' ', parts);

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
        Turn turn,
        string question,
        (string, string)? history,
        string before,
        AnswerMaterial material,
        AnswerPlan plan,
        TimeSpan pausedAt)
    {
        public Turn Turn { get; } = turn;
        public string Question { get; } = question;
        public (string, string)? History { get; } = history;
        public string Before { get; } = before;
        public AnswerMaterial Material { get; } = material;
        public AnswerPlan Plan { get; } = plan;
        public TimeSpan PausedAt { get; } = pausedAt;
        public Stopwatch Watch { get; } = Stopwatch.StartNew();
        public CancellationTokenSource Cancel { get; } = new();
        public string Answer { get; set; } = string.Empty;
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public bool Held { get; set; }
        public bool Logged { get; set; }
        public bool Saved { get; set; }
        public Task Work { get; set; } = Task.CompletedTask;
    }
}
