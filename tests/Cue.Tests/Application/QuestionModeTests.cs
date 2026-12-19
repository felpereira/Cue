using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;

namespace Cue.Tests.Application;

public class QuestionModeTests
{
    private sealed class NamedTranscriber(string name, bool isAvailable = true, bool slow = false) : ITranscriber
    {
        public bool IsAvailable => isAvailable;

        public async Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken)
        {
            if (slow)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return name;
        }
    }

    private sealed class RememberingTranscriber(string name) : ITranscriber
    {
        public string? Previous { get; private set; }

        public bool IsAvailable => true;

        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
            Task.FromResult(name);

        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, string? previousText, CancellationToken cancellationToken)
        {
            Previous = previousText;
            return Task.FromResult(name);
        }
    }

    private static Task<string> Transcribe(ITranscriber transcriber) =>
        transcriber.TranscribeAsync(new short[320], CancellationToken.None);

    [Fact]
    public async Task TheFastModelIsUsedOnlyWhileTheModeIsOn()
    {
        var mode = new QuestionMode();
        var transcriber = new SwitchingTranscriber(new NamedTranscriber("normal"), new NamedTranscriber("fast"), mode);

        Assert.Equal("normal", await Transcribe(transcriber));
        mode.TurnOn();
        Assert.Equal("fast", await Transcribe(transcriber));
        mode.TurnOff();
        Assert.Equal("normal", await Transcribe(transcriber));
    }

    [Fact]
    public async Task TheEarlierWordsOfTheQuestionReachTheModelThatIsInUse()
    {
        var mode = new QuestionMode();
        var normal = new RememberingTranscriber("normal");
        var fast = new RememberingTranscriber("fast");
        var transcriber = new SwitchingTranscriber(normal, fast, mode);

        await transcriber.TranscribeAsync(new short[320], "antes", CancellationToken.None);
        mode.TurnOn();
        await transcriber.TranscribeAsync(new short[320], "como você usaria", CancellationToken.None);

        Assert.Equal("antes", normal.Previous);
        Assert.Equal("como você usaria", fast.Previous);
    }

    [Fact]
    public async Task WithoutTheFastModelTheNormalOneIsUsed()
    {
        var mode = new QuestionMode();
        var transcriber = new SwitchingTranscriber(
            new NamedTranscriber("normal"), new NamedTranscriber("fast", isAvailable: false), mode);
        mode.TurnOn();

        Assert.Equal("normal", await Transcribe(transcriber));
    }

    [Fact]
    public async Task ASlowTranscriptionIsRedoneWithTheFastModelWhenTheModeTurnsOn()
    {
        var mode = new QuestionMode();
        var transcriber = new SwitchingTranscriber(new NamedTranscriber("normal", slow: true), new NamedTranscriber("fast"), mode);
        var running = Transcribe(transcriber);

        mode.TurnOn();

        Assert.Equal("fast", await running.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task UtterancesAreNotImprovedInQuestionMode()
    {
        var mode = new QuestionMode();
        var llm = new FakeLlm((_, _) => "melhorada");
        var chain = new ImprovementChain(
            new SegmentImprover(llm, new ListLogger<SegmentImprover>()),
            new InMemoryRepository(), null, new ListLogger<ImprovementChain>(), mode);
        mode.TurnOn();

        chain.Add(new TranscriptSegment(Guid.NewGuid(), AudioSource.Me, TimeSpan.Zero, "um"));
        chain.Add(new TranscriptSegment(Guid.NewGuid(), AudioSource.Me, TimeSpan.FromSeconds(1), "dois"));
        await chain.CompleteAsync();

        Assert.Empty(llm.Requests);
    }

    [Fact]
    public void TurningOnCancelsTheBackgroundWorkOnceAndTurningOffRenewsTheToken()
    {
        var mode = new QuestionMode();
        var changes = new List<bool>();
        mode.Changed += changes.Add;
        var before = mode.BackgroundToken;

        mode.TurnOn();
        mode.TurnOn();

        Assert.True(before.IsCancellationRequested);
        mode.TurnOff();
        Assert.False(mode.BackgroundToken.IsCancellationRequested);
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public void TheLiveWindowShowsTheAnswerAfterItsQuestionAndRawTextWhileNothingIsImproved()
    {
        var meeting = Guid.NewGuid();
        var view = new LiveTranscriptView(DateTimeOffset.UtcNow, TranscriptDisplayMode.ImprovedOnly, () => true);
        view.Add(new TranscriptSegment(meeting, AudioSource.Me, TimeSpan.FromSeconds(20), "eu acho que sim"));
        view.Add(new TranscriptSegment(meeting, AudioSource.System, TimeSpan.FromSeconds(10), "Você usou Kafka?"));
        var answer = new QuestionAnswer(meeting, TimeSpan.FromSeconds(10), "Você usou Kafka?", "Sim,\nusei.");

        Assert.Equal(1, view.Add(answer));
        Assert.Equal(-1, view.Add(answer));

        Assert.Equal(ViewLineKind.Answer, view.Lines[1].Kind);
        Assert.Equal("» Resposta sugerida: Sim, usei.", view.Lines[1].Text);
        Assert.Equal(3, view.Lines.Count);
    }
}
