using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class MeetingSessionTests
{
    private sealed class FakeSummaryGenerator : ISummaryGenerator
    {
        public List<Meeting> Requests { get; } = new();

        public Task GenerateAsync(Meeting meeting, CancellationToken cancellationToken)
        {
            Requests.Add(meeting);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLlmCheck : ILlmHealthCheck
    {
        private readonly string? problem;
        private readonly Func<bool>? captureStarted;

        public FakeLlmCheck(string? problem, Func<bool>? captureStarted = null)
        {
            this.problem = problem;
            this.captureStarted = captureStarted;
        }

        public int Calls { get; private set; }
        public bool? CaptureHadStarted { get; private set; }

        public Task<string?> CheckAsync(CancellationToken cancellationToken)
        {
            Calls++;
            CaptureHadStarted = captureStarted?.Invoke();
            return Task.FromResult(problem);
        }
    }

    private sealed class FakeReadiness : IReadinessCheck
    {
        private readonly string[] problems;
        private readonly Exception? failure;

        public FakeReadiness(params string[] problems) => this.problems = problems;

        public FakeReadiness(Exception failure)
        {
            problems = [];
            this.failure = failure;
        }

        public Task<IReadOnlyList<string>> CheckAsync(CancellationToken cancellationToken) =>
            failure is null ? Task.FromResult<IReadOnlyList<string>>(problems) : throw failure;
    }

    private sealed class Rig
    {
        public FakeCaptureSource Me { get; } = new(AudioSource.Me);
        public FakeCaptureSource System { get; } = new(AudioSource.System);
        public InMemoryRepository Repository { get; } = new();
        public FakeNotifier Notifier { get; } = new();
        public FakeIndicator Indicator { get; } = new();
        public FakeSummaryGenerator Summary { get; } = new();
        public ListLogger<MeetingSession> Logger { get; } = new();
        public SessionFeed Feed { get; } = new();
        public List<CaptureStatus> Statuses { get; } = new();
        public MeetingSession Session { get; private set; } = null!;

        public static Rig Create(bool transcriberAvailable = true, Action<Rig>? configure = null, Func<Rig, ILlmHealthCheck>? llmCheck = null, Func<Rig, SegmentImprover>? improver = null, IReadOnlyList<IReadinessCheck>? readiness = null)
        {
            var rig = new Rig();
            configure?.Invoke(rig);
            rig.Feed.StatusChanged += rig.Statuses.Add;
            rig.Session = new MeetingSession(
                [rig.Me, rig.System],
                new FakeTranscriber(_ => "fala", transcriberAvailable),
                rig.Repository,
                rig.Summary,
                rig.Notifier,
                rig.Indicator,
                new FakeClock(),
                rig.Logger,
                new ListLogger<TranscriptionPipeline>(),
                rig.Feed,
                llmCheck?.Invoke(rig),
                improver?.Invoke(rig),
                readiness);
            return rig;
        }
    }

    private static void Speak(FakeCaptureSource source)
    {
        var tone = new short[16000];
        for (var i = 0; i < tone.Length; i++)
        {
            tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000));
        }

        source.Emit(tone);
        source.Emit(new short[16000]);
    }

    [Fact]
    public async Task StartOpensSessionAndLightsIndicator()
    {
        var rig = Rig.Create();

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.True(rig.Session.IsActive);
        Assert.True(rig.Me.Started);
        Assert.True(rig.System.Started);
        Assert.Equal([true], rig.Indicator.States);
        Assert.Equal(MeetingStatus.Active, Assert.Single(rig.Repository.Meetings).Status);
    }

    [Fact]
    public async Task StopClosesSessionAndClearsIndicator()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        await rig.Session.StopAsync(CancellationToken.None);

        Assert.False(rig.Session.IsActive);
        Assert.True(rig.Me.Stopped);
        Assert.True(rig.System.Stopped);
        Assert.Equal([true, false], rig.Indicator.States);
        Assert.Equal(MeetingStatus.Ended, rig.Repository.Meetings[^1].Status);
    }

    [Fact]
    public async Task StopGeneratesSummary()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.Me);

        await rig.Session.StopAsync(CancellationToken.None);

        Assert.Equal(AudioSource.Me, Assert.Single(rig.Repository.Segments).Source);
        var requested = Assert.Single(rig.Summary.Requests);
        Assert.Equal(rig.Repository.Meetings[0].Id, requested.Id);
    }

    [Fact]
    public async Task StartWhileActiveIsIgnored()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.Single(rig.Repository.Meetings);
        Assert.Equal([true], rig.Indicator.States);
    }

    [Fact]
    public async Task MissingModelNotifiesAndDoesNotCapture()
    {
        var rig = Rig.Create(transcriberAvailable: false);

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.False(rig.Session.IsActive);
        Assert.False(rig.Me.Started);
        Assert.False(rig.System.Started);
        Assert.Empty(rig.Indicator.States);
        Assert.Contains(rig.Notifier.Notifications, n => n.Message == "Modelo de transcrição ausente");
        Assert.Contains(rig.Logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task SourceFailureKeepsOtherSourceRunning()
    {
        var rig = Rig.Create(configure: r => r.Me.ThrowOnStart = true);

        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.System);
        rig.System.Fail(new InvalidOperationException("device removed"));
        await rig.Session.StopAsync(CancellationToken.None);

        Assert.False(rig.Me.Started);
        Assert.True(rig.System.Started);
        Assert.Equal(AudioSource.System, Assert.Single(rig.Repository.Segments).Source);
        Assert.Equal(2, rig.Logger.Entries.Count(e => e.Level == LogLevel.Error));
    }

    [Fact]
    public async Task AllSourcesFailingToStartDoesNotLeaveSessionActive()
    {
        var rig = Rig.Create(configure: r =>
        {
            r.Me.ThrowOnStart = true;
            r.System.ThrowOnStart = true;
        });

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.False(rig.Session.IsActive);
        Assert.DoesNotContain(true, rig.Indicator.States);
        Assert.Empty(rig.Summary.Requests);
    }

    [Fact]
    public async Task EmptySessionSkipsSummary()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        await rig.Session.StopAsync(CancellationToken.None);

        Assert.Empty(rig.Summary.Requests);
        Assert.Contains(rig.Logger.Entries, e => e.Message.Contains("sessão vazia"));
    }

    [Fact]
    public async Task ShutdownStopsActiveSession()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.System);

        await rig.Session.DisposeAsync();

        Assert.False(rig.Session.IsActive);
        Assert.True(rig.System.Stopped);
        Assert.Single(rig.Summary.Requests);
    }

    [Fact]
    public async Task StopSurvivesRepositoryFailureAfterCaptureEnds()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.Me);
        rig.Repository.ThrowOnListSegments = true;

        var exception = await Record.ExceptionAsync(() => rig.Session.StopAsync(CancellationToken.None));

        Assert.Null(exception);
        Assert.False(rig.Session.IsActive);
        Assert.Equal([true, false], rig.Indicator.States);
        Assert.Contains(rig.Logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task MidCaptureFailureOfOneSourceKeepsTheOtherCapturing()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        rig.Me.Fail(new InvalidOperationException("microphone unplugged"));
        Speak(rig.System);
        await rig.Session.StopAsync(CancellationToken.None);

        Assert.Equal(AudioSource.System, Assert.Single(rig.Repository.Segments).Source);
        Assert.Contains(rig.Logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("failed during capture"));
        Assert.Single(rig.Summary.Requests);
    }

    private static async Task WaitForSegmentsAsync(Rig rig, int count)
    {
        for (var attempt = 0; attempt < 150 && rig.Repository.Segments.Count < count; attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(rig.Repository.Segments.Count >= count, "the segment was not persisted in time");
    }

    [Fact]
    public async Task FlushImprovesThePendingUtteranceOfTheCurrentMeeting()
    {
        var rig = Rig.Create(improver: _ => new SegmentImprover(
            new FakeLlm((_, _) => "Fala melhorada."), new ListLogger<SegmentImprover>()));
        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.Me);
        await WaitForSegmentsAsync(rig, 1);
        Assert.False(rig.Repository.Segments[0].IsImproved);

        await rig.Session.FlushAsync(rig.Session.Current!.Id, CancellationToken.None);

        var segment = Assert.Single(rig.Repository.Segments);
        Assert.Equal("Fala melhorada.", segment.Text);
        Assert.True(segment.IsImproved);
    }

    [Fact]
    public async Task FlushIgnoresAnotherMeeting()
    {
        var rig = Rig.Create(improver: _ => new SegmentImprover(
            new FakeLlm((_, _) => "Fala melhorada."), new ListLogger<SegmentImprover>()));
        await rig.Session.StartAsync(CancellationToken.None);
        Speak(rig.Me);
        await WaitForSegmentsAsync(rig, 1);

        await rig.Session.FlushAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.False(rig.Repository.Segments[0].IsImproved);
    }

    [Fact]
    public async Task LlmCheckFailureBlocksTheCaptureAndReportsTheError()
    {
        var rig = Rig.Create(llmCheck: _ => new FakeLlmCheck("O Ollama não respondeu em localhost"));

        var problems = await rig.Session.StartAsync(CancellationToken.None);

        Assert.Equal(["O Ollama não respondeu em localhost"], problems);
        Assert.False(rig.Session.IsActive);
        Assert.False(rig.Me.Started);
        Assert.Contains(
            rig.Notifier.Notifications,
            n => n.Message == "Captura não iniciada: O Ollama não respondeu em localhost");
        Assert.Equal(CaptureState.NotReady, rig.Feed.Status.State);
        Assert.Equal("O Ollama não respondeu em localhost", rig.Feed.Status.Warning);
        Assert.Empty(rig.Repository.Meetings);
    }

    [Fact]
    public async Task ReadinessProblemsAreAllReportedAndBlockTheCapture()
    {
        var rig = Rig.Create(readiness: [new FakeReadiness("Nenhum microfone ativo"), new FakeReadiness("Modelo só em inglês")]);

        var problems = await rig.Session.StartAsync(CancellationToken.None);

        Assert.Equal(["Nenhum microfone ativo", "Modelo só em inglês"], problems);
        Assert.False(rig.Me.Started);
        Assert.Equal("Captura não iniciada: Nenhum microfone ativo; Modelo só em inglês", LiveTranscriptView.Describe(rig.Feed.Status));
    }

    [Fact]
    public async Task ACheckThatThrowsBlocksTheCapture()
    {
        var rig = Rig.Create(readiness: [new FakeReadiness(new InvalidOperationException("boom"))]);

        var problems = await rig.Session.StartAsync(CancellationToken.None);

        Assert.Single(problems);
        Assert.False(rig.Session.IsActive);
    }

    [Fact]
    public async Task PassingChecksLetTheCaptureStart()
    {
        var rig = Rig.Create(readiness: [new FakeReadiness()]);

        var problems = await rig.Session.StartAsync(CancellationToken.None);

        Assert.Empty(problems);
        Assert.True(rig.Session.IsActive);
    }

    [Fact]
    public async Task LlmCheckRunsBeforeCaptureStarts()
    {
        FakeLlmCheck? check = null;
        var rig = Rig.Create(llmCheck: r => check = new FakeLlmCheck(null, () => r.Me.Started));

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.Equal(1, check!.Calls);
        Assert.False(check.CaptureHadStarted);
        Assert.True(rig.Me.Started);
    }

    [Fact]
    public async Task LlmReadyDoesNotNotifyNorWarn()
    {
        var rig = Rig.Create(llmCheck: _ => new FakeLlmCheck(null));

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.Empty(rig.Notifier.Notifications);
        Assert.Null(rig.Feed.Status.Warning);
    }

    [Fact]
    public async Task PublishesCapturingWithActiveSourcesOnStart()
    {
        var rig = Rig.Create();

        await rig.Session.StartAsync(CancellationToken.None);

        var status = Assert.Single(rig.Statuses);
        Assert.Equal(CaptureState.Capturing, status.State);
        Assert.Equal([AudioSource.Me, AudioSource.System], status.ActiveSources.OrderBy(s => s));
        Assert.Empty(status.FailedSources);
        Assert.Equal(rig.Repository.Meetings[0].StartedAt, status.MeetingStartedAt);
    }

    [Fact]
    public async Task PublishesStoppedOnStop()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        await rig.Session.StopAsync(CancellationToken.None);

        Assert.Equal(CaptureState.Stopped, rig.Statuses[^1].State);
        Assert.Equal(CaptureState.Stopped, rig.Feed.Status.State);
    }

    [Fact]
    public async Task PublishesModelMissing()
    {
        var rig = Rig.Create(transcriberAvailable: false);

        await rig.Session.StartAsync(CancellationToken.None);

        Assert.Equal(CaptureState.ModelMissing, Assert.Single(rig.Statuses).State);
        Assert.False(rig.Me.Started);
    }

    [Fact]
    public async Task PublishesFailedSourceWithItsOrigin()
    {
        var rig = Rig.Create();
        await rig.Session.StartAsync(CancellationToken.None);

        rig.Me.Fail(new InvalidOperationException("microphone unplugged"));

        var status = rig.Statuses[^1];
        Assert.Equal(CaptureState.Capturing, status.State);
        Assert.Equal([AudioSource.System], status.ActiveSources);
        Assert.Equal([AudioSource.Me], status.FailedSources);
    }

    [Fact]
    public async Task SourceFailingToStartIsReportedAsFailed()
    {
        var rig = Rig.Create(configure: r => r.Me.ThrowOnStart = true);

        await rig.Session.StartAsync(CancellationToken.None);

        var status = Assert.Single(rig.Statuses);
        Assert.Equal([AudioSource.System], status.ActiveSources);
        Assert.Equal([AudioSource.Me], status.FailedSources);
    }

    [Fact]
    public async Task AllSourcesFailingToStartPublishesStopped()
    {
        var rig = Rig.Create(configure: r =>
        {
            r.Me.ThrowOnStart = true;
            r.System.ThrowOnStart = true;
        });

        await rig.Session.StartAsync(CancellationToken.None);

        var status = Assert.Single(rig.Statuses);
        Assert.Equal(CaptureState.Stopped, status.State);
        Assert.Equal([AudioSource.Me, AudioSource.System], status.FailedSources.OrderBy(s => s));
    }
}
