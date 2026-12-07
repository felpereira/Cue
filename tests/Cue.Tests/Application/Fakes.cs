using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public sealed class EventLog
{
    public List<string> Entries { get; } = new();
}

public sealed class InMemoryRepository : IMeetingRepository
{
    private readonly EventLog? log;

    public InMemoryRepository(EventLog? log = null) => this.log = log;

    public List<Meeting> Meetings { get; } = new();
    public List<TranscriptSegment> Segments { get; } = new();
    public List<SuggestedQuestion> Questions { get; } = new();
    public List<(Guid MeetingId, MeetingSummary Summary, string? FilePath)> Summaries { get; } = new();
    public bool ThrowOnSaveSummary { get; set; }
    public bool ThrowOnListSegments { get; set; }

    public Task SaveMeetingAsync(Meeting meeting, CancellationToken cancellationToken)
    {
        Meetings.Add(meeting);
        return Task.CompletedTask;
    }

    public Task AppendSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken)
    {
        lock (Segments)
        {
            Segments.Add(segment);
        }

        return Task.CompletedTask;
    }

    public Task UpdateSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken)
    {
        lock (Segments)
        {
            var index = Segments.FindIndex(s =>
                s.MeetingId == segment.MeetingId && s.Source == segment.Source
                && (long)s.StartOffset.TotalMilliseconds == (long)segment.StartOffset.TotalMilliseconds);
            if (index >= 0)
            {
                Segments[index] = segment;
            }
        }

        return Task.CompletedTask;
    }

    public Task AppendQuestionAsync(SuggestedQuestion question, CancellationToken cancellationToken)
    {
        Questions.Add(question);
        log?.Entries.Add($"persist:{question.Text}");
        return Task.CompletedTask;
    }

    public List<QuestionAnswer> Answers { get; } = new();

    public Task AppendAnswerAsync(QuestionAnswer answer, CancellationToken cancellationToken)
    {
        lock (Answers)
        {
            Answers.Add(answer);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<QuestionAnswer>> ListAnswersAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        lock (Answers)
        {
            return Task.FromResult<IReadOnlyList<QuestionAnswer>>(Answers.Where(a => a.MeetingId == meetingId).ToList());
        }
    }

    public Task SaveSummaryAsync(Guid meetingId, MeetingSummary summary, string? filePath, CancellationToken cancellationToken)
    {
        if (ThrowOnSaveSummary)
        {
            throw new InvalidOperationException("sqlite down");
        }

        Summaries.Add((meetingId, summary, filePath));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<TranscriptSegment>> ListSegmentsAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        if (ThrowOnListSegments)
        {
            throw new InvalidOperationException("sqlite down");
        }

        lock (Segments)
        {
            return Task.FromResult<IReadOnlyList<TranscriptSegment>>(
                Segments.Where(s => s.MeetingId == meetingId).OrderBy(s => s.StartOffset).ToList());
        }
    }

    public Task<IReadOnlyList<SuggestedQuestion>> ListQuestionsAsync(Guid meetingId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SuggestedQuestion>>(Questions.Where(q => q.MeetingId == meetingId).ToList());
}

public sealed class FakeTranscriber : ITranscriber
{
    private readonly Func<int, string> respond;

    public FakeTranscriber(Func<int, string> respond, bool isAvailable = true)
    {
        this.respond = respond;
        IsAvailable = isAvailable;
    }

    public bool IsAvailable { get; }
    public int Calls { get; private set; }

    public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken)
    {
        var call = ++Calls;
        return Task.FromResult(respond(call));
    }
}

public sealed class FakeLlm : ILlmClient
{
    private readonly Func<string, string, string> respond;

    public FakeLlm(Func<string, string, string> respond) => this.respond = respond;

    public List<(string System, string User)> Requests { get; } = new();

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        Requests.Add((systemPrompt, userPrompt));
        return Task.FromResult(respond(systemPrompt, userPrompt));
    }

    public static FakeLlm Offline() =>
        new((_, _) => throw new LlmUnavailableException("offline"));
}

public sealed class FakePromptProvider : IPromptProvider
{
    private readonly Func<PromptKind, string> respond;

    public FakePromptProvider(Func<PromptKind, string> respond) => this.respond = respond;

    public string Get(PromptKind kind) => respond(kind);
}

public sealed class FakeImprovementFlush : IImprovementFlush
{
    private readonly Func<Guid, CancellationToken, Task> run;

    public FakeImprovementFlush(Func<Guid, CancellationToken, Task> run) => this.run = run;

    public List<Guid> Calls { get; } = new();

    public Task FlushAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        Calls.Add(meetingId);
        return run(meetingId, cancellationToken);
    }
}

public sealed class FakeNotifier : INotifier
{
    private readonly EventLog? log;

    public FakeNotifier(EventLog? log = null) => this.log = log;

    public List<(string Title, string Message)> Notifications { get; } = new();
    public List<IReadOnlyList<string>> QuestionToasts { get; } = new();

    public void Notify(string title, string message) => Notifications.Add((title, message));

    public void NotifyQuestions(IReadOnlyList<string> questions)
    {
        QuestionToasts.Add(questions);
        log?.Entries.Add("toast");
    }
}

public sealed class FakeIndicator : ICaptureIndicator
{
    public List<bool> States { get; } = new();

    public void SetActive(bool isActive) => States.Add(isActive);
}

public sealed class FakeClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);
}

public sealed class FakeFileWriter : ISummaryFileWriter
{
    public List<(DateTimeOffset StartedAt, string Markdown)> Files { get; } = new();
    public bool Throw { get; set; }

    public Task<string> WriteAsync(DateTimeOffset startedAt, string markdown, CancellationToken cancellationToken)
    {
        if (Throw)
        {
            throw new IOException("disk full");
        }

        Files.Add((startedAt, markdown));
        return Task.FromResult(@"C:\Cue\resumo.md");
    }
}

public sealed class FakeCaptureSource : IAudioCaptureSource
{
    public FakeCaptureSource(AudioSource source) => Source = source;

    public AudioSource Source { get; }
    public bool Started { get; private set; }
    public bool Stopped { get; private set; }
    public bool ThrowOnStart { get; set; }

    public event Action<ReadOnlyMemory<short>>? PcmAvailable;

    public event Action<Exception>? Failed;

    public void Start()
    {
        if (ThrowOnStart)
        {
            throw new InvalidOperationException("no device");
        }

        Started = true;
    }

    public void Stop() => Stopped = true;

    public void Dispose()
    {
    }

    public void Emit(short[] pcm) => PcmAvailable?.Invoke(pcm);

    public void Fail(Exception exception) => Failed?.Invoke(exception);
}

public sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception)));
}
