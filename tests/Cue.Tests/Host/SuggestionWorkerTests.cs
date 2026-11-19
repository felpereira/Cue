using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Cue.Host;
using Cue.Tests.Application;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Host;

public class SuggestionWorkerTests
{
    private sealed class NoSummary : ISummaryGenerator
    {
        public Task GenerateAsync(Meeting meeting, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class Rig
    {
        public InMemoryRepository Repository { get; } = new();
        public FakeNotifier Notifier { get; } = new();
        public FakeLlm Llm { get; } = new((_, _) => "{\"perguntas\":[\"O que são verticalizadas?\"]}");
        public MeetingSession Session { get; }
        public SuggestionWorker Worker { get; }
        public ListLogger<SuggestionWorker> Logger { get; } = new();
        public FakeClock Clock { get; } = new();

        public Rig()
        {
            Session = new MeetingSession(
                [new FakeCaptureSource(AudioSource.Me), new FakeCaptureSource(AudioSource.System)],
                new FakeTranscriber(_ => "fala"),
                Repository,
                new NoSummary(),
                Notifier,
                new FakeIndicator(),
                Clock,
                new ListLogger<MeetingSession>(),
                new ListLogger<TranscriptionPipeline>());
            var cycle = new SuggestionCycle(Llm, Repository, Notifier, new FakeClock(), new ListLogger<SuggestionCycle>());
            Worker = new SuggestionWorker(Session, cycle, SuggestionInterval.FromSeconds(420), Clock, Logger);
        }
    }

    [Fact]
    public async Task RunsCycleOnlyWhileSessionActive()
    {
        var rig = new Rig();

        await rig.Worker.RunOnceAsync(CancellationToken.None);
        Assert.Empty(rig.Llm.Requests);

        await rig.Session.StartAsync(CancellationToken.None);
        rig.Repository.Segments.Add(
            new TranscriptSegment(rig.Session.Current!.Id, AudioSource.System, TimeSpan.FromSeconds(3), "as verticalizadas", isImproved: true));
        await rig.Worker.RunOnceAsync(CancellationToken.None);

        Assert.Single(rig.Llm.Requests);
        Assert.Equal(["O que são verticalizadas?"], Assert.Single(rig.Notifier.QuestionToasts));
    }

    [Fact]
    public async Task SwallowsCycleException()
    {
        var rig = new Rig();
        await rig.Session.StartAsync(CancellationToken.None);
        rig.Repository.ThrowOnListSegments = true;

        var exception = await Record.ExceptionAsync(() => rig.Worker.RunOnceAsync(CancellationToken.None));

        Assert.Null(exception);
        Assert.Contains(rig.Logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task TickRunsOnlyAfterAFullIntervalSinceSessionStartAndSinceTheLastCycle()
    {
        var rig = new Rig();
        await rig.Session.StartAsync(CancellationToken.None);
        rig.Repository.Segments.Add(
            new TranscriptSegment(rig.Session.Current!.Id, AudioSource.System, TimeSpan.FromSeconds(3), "primeiro", isImproved: true));
        var start = rig.Clock.UtcNow;

        rig.Clock.UtcNow = start.AddMinutes(6);
        await rig.Worker.TickAsync(CancellationToken.None);
        Assert.Empty(rig.Llm.Requests);

        rig.Clock.UtcNow = start.AddMinutes(7);
        await rig.Worker.TickAsync(CancellationToken.None);
        Assert.Single(rig.Llm.Requests);

        rig.Repository.Segments.Add(
            new TranscriptSegment(rig.Session.Current.Id, AudioSource.System, TimeSpan.FromMinutes(8), "segundo", isImproved: true));
        rig.Clock.UtcNow = start.AddMinutes(13);
        await rig.Worker.TickAsync(CancellationToken.None);
        Assert.Single(rig.Llm.Requests);

        rig.Clock.UtcNow = start.AddMinutes(14);
        await rig.Worker.TickAsync(CancellationToken.None);
        Assert.Equal(2, rig.Llm.Requests.Count);
    }

    private sealed class HangingLlm : ILlmClient
    {
        public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return string.Empty;
        }
    }

    [Fact]
    public async Task StoppingTheSessionCancelsACycleInFlight()
    {
        var repository = new InMemoryRepository();
        var notifier = new FakeNotifier();
        var session = new MeetingSession(
            [new FakeCaptureSource(AudioSource.Me), new FakeCaptureSource(AudioSource.System)],
            new FakeTranscriber(_ => "fala"), repository, new NoSummary(), notifier, new FakeIndicator(),
            new FakeClock(), new ListLogger<MeetingSession>(), new ListLogger<TranscriptionPipeline>());
        var cycle = new SuggestionCycle(new HangingLlm(), repository, notifier, new FakeClock(), new ListLogger<SuggestionCycle>());
        var worker = new SuggestionWorker(session, cycle, SuggestionInterval.FromSeconds(420), new FakeClock(), new ListLogger<SuggestionWorker>());
        await session.StartAsync(CancellationToken.None);
        repository.Segments.Add(new TranscriptSegment(session.Current!.Id, AudioSource.System, TimeSpan.FromSeconds(3), "texto", isImproved: true));
        var running = worker.RunOnceAsync(CancellationToken.None);

        await session.StopAsync(CancellationToken.None);
        await running.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(notifier.QuestionToasts);
        Assert.Empty(repository.Questions);
    }
}
