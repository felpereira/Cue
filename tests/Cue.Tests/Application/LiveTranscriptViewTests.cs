using Cue.Application;
using Cue.Domain;

namespace Cue.Tests.Application;

public class LiveTranscriptViewTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid MeetingId = Guid.NewGuid();

    private static TranscriptSegment Segment(AudioSource source, int seconds, string text) =>
        new(MeetingId, source, TimeSpan.FromSeconds(seconds), text);

    private static SuggestedQuestion Question(string text, int secondsAfterStart) =>
        new(MeetingId, text, Start.AddSeconds(secondsAfterStart));

    private static CaptureStatus Capturing(
        AudioSource[] active, AudioSource[] failed, string? warning = null) =>
        new(CaptureState.Capturing, active.ToHashSet(), failed.ToHashSet(), warning, Start);

    [Fact]
    public void FormatsSpeechWithSourceAndOffset()
    {
        var view = new LiveTranscriptView(Start);

        view.Add(Segment(AudioSource.Me, 192, "texto da fala"));

        var line = Assert.Single(view.Lines);
        Assert.Equal(ViewLineKind.Speech, line.Kind);
        Assert.Equal("[Me 00:03:12] texto da fala", line.Text);
    }

    [Fact]
    public void FormatsQuestionWithPrefix()
    {
        var view = new LiveTranscriptView(Start);

        view.Add(Question("O que são verticalizadas?", 200));

        var line = Assert.Single(view.Lines);
        Assert.Equal(ViewLineKind.Question, line.Kind);
        Assert.Equal("? O que são verticalizadas?", line.Text);
    }

    [Fact]
    public void LoadOrdersSnapshotAndPlacesQuestionsByShownAt()
    {
        var view = new LiveTranscriptView(Start);

        view.Load(
            [Segment(AudioSource.System, 250, "terceira"), Segment(AudioSource.Me, 10, "primeira"), Segment(AudioSource.System, 100, "segunda")],
            [Question("Quem decide?", 120)]);

        Assert.Equal(
            ["[Me 00:00:10] primeira", "[System 00:01:40] segunda", "? Quem decide?", "[System 00:04:10] terceira"],
            view.Lines.Select(l => l.Text));
    }

    [Fact]
    public void LiveEventsAppendAfterSnapshot()
    {
        var view = new LiveTranscriptView(Start);
        view.Load([Segment(AudioSource.Me, 10, "do histórico")], []);

        var index = view.Add(Segment(AudioSource.System, 20, "ao vivo"));

        Assert.Equal(1, index);
        Assert.Equal(["[Me 00:00:10] do histórico", "[System 00:00:20] ao vivo"], view.Lines.Select(l => l.Text));
    }

    [Fact]
    public void EventAlreadyInSnapshotIsIgnored()
    {
        var view = new LiveTranscriptView(Start);
        var segment = Segment(AudioSource.Me, 10, "uma vez só");
        var question = Question("Pergunta?", 15);
        view.Load([segment], [question]);

        var segmentIndex = view.Add(segment);
        var questionIndex = view.Add(question);

        Assert.Equal(-1, segmentIndex);
        Assert.Equal(-1, questionIndex);
        Assert.Equal(2, view.Lines.Count);
    }

    [Fact]
    public void LiveSegmentAndItsMillisecondStoredCopyAreOneLine()
    {
        var view = new LiveTranscriptView(Start);
        var live = new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromTicks(123456789), "uma fala");
        var stored = new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromMilliseconds(12345), "uma fala");
        view.Add(live);

        view.Load([stored], []);

        Assert.Equal("[System 00:00:12] uma fala", Assert.Single(view.Lines).Text);
    }

    [Fact]
    public void UpgradeReplacesTheRawLineWithTheImprovedOneKeepingTheOrder()
    {
        var view = new LiveTranscriptView(Start);
        view.Add(Segment(AudioSource.Me, 5, "antes"));
        view.Add(new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromTicks(123456789), "o irais"));
        view.Add(Segment(AudioSource.Me, 30, "depois"));
        var improved = new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromMilliseconds(12345), "O Irã.", isImproved: true);

        var changed = view.Upgrade(improved);

        Assert.True(changed);
        Assert.Equal(
            ["[Me 00:00:05] antes", "[System 00:00:12] o irais\n   ↳ O Irã.", "[Me 00:00:30] depois"],
            view.Lines.Select(l => l.Text));
        Assert.False(view.Upgrade(improved));
        Assert.False(view.Upgrade(new TranscriptSegment(MeetingId, AudioSource.Me, TimeSpan.FromSeconds(99), "x", isImproved: true)));
    }

    [Fact]
    public void LoadUpgradesARawLineAlreadyShown()
    {
        var view = new LiveTranscriptView(Start);
        view.Add(Segment(AudioSource.Me, 5, "o irais"));

        view.Load([new TranscriptSegment(MeetingId, AudioSource.Me, TimeSpan.FromSeconds(5), "O Irã.", isImproved: true)], []);

        Assert.Equal("[Me 00:00:05] o irais\n   ↳ O Irã.", Assert.Single(view.Lines).Text);
    }

    [Fact]
    public void BothShowsAnImprovedSegmentLoadedFromHistoryWithoutTheOriginal()
    {
        var view = new LiveTranscriptView(Start);

        view.Load([new TranscriptSegment(MeetingId, AudioSource.Me, TimeSpan.FromSeconds(5), "O Irã.", isImproved: true)], []);

        Assert.Equal("[Me 00:00:05] O Irã.", Assert.Single(view.Lines).Text);
    }

    [Fact]
    public void ImprovedOnlyHidesTheRawLineUntilItIsImproved()
    {
        var view = new LiveTranscriptView(Start, TranscriptDisplayMode.ImprovedOnly);
        view.Add(Segment(AudioSource.Me, 5, "antes"));
        var index = view.Add(Segment(AudioSource.System, 12, "o irais"));

        Assert.Equal(-1, index);
        Assert.Empty(view.Lines);

        var changed = view.Upgrade(new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromSeconds(12), "O Irã.", isImproved: true));

        Assert.True(changed);
        Assert.Equal("[System 00:00:12] O Irã.", Assert.Single(view.Lines).Text);
    }

    [Fact]
    public void ImprovedOnlyKeepsTheOrderAmongTheImprovedLines()
    {
        var view = new LiveTranscriptView(Start, TranscriptDisplayMode.ImprovedOnly);
        view.Add(Segment(AudioSource.Me, 5, "um"));
        view.Add(Segment(AudioSource.System, 12, "dois"));
        view.Upgrade(new TranscriptSegment(MeetingId, AudioSource.System, TimeSpan.FromSeconds(12), "Dois.", isImproved: true));

        view.Upgrade(new TranscriptSegment(MeetingId, AudioSource.Me, TimeSpan.FromSeconds(5), "Um.", isImproved: true));

        Assert.Equal(["[Me 00:00:05] Um.", "[System 00:00:12] Dois."], view.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ImprovedOnlyShowsAnImprovedSegmentLoadedFromHistory()
    {
        var view = new LiveTranscriptView(Start, TranscriptDisplayMode.ImprovedOnly);

        view.Load(
            [
                new TranscriptSegment(MeetingId, AudioSource.Me, TimeSpan.FromSeconds(5), "Melhorada.", isImproved: true),
                Segment(AudioSource.System, 9, "ainda crua"),
            ],
            []);

        Assert.Equal("[Me 00:00:05] Melhorada.", Assert.Single(view.Lines).Text);
    }

    [Fact]
    public void DescribesStoppedWithFailedSources() =>
        Assert.Equal(
            "Captura parada | Falha: Me, System",
            LiveTranscriptView.Describe(CaptureStatus.Stopped with { FailedSources = new HashSet<AudioSource> { AudioSource.System, AudioSource.Me } }));

    [Fact]
    public void EventsBeforeLoadSurviveTheLoad()
    {
        var view = new LiveTranscriptView(Start);
        view.Add(Segment(AudioSource.System, 30, "chegou durante a leitura"));

        view.Load(
            [Segment(AudioSource.Me, 10, "histórico"), Segment(AudioSource.System, 30, "chegou durante a leitura")],
            []);

        Assert.Equal(
            ["[Me 00:00:10] histórico", "[System 00:00:30] chegou durante a leitura"],
            view.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ReplacesControlCharactersAndLineBreaks()
    {
        var view = new LiveTranscriptView(Start);

        view.Add(Segment(AudioSource.Me, 5, "linha um\r\nlinha\tdois\u0007fim" + (char)0x2028 + "e" + (char)0x2029 + "fim"));
        view.Add(Question("Quem\ndecide?", 6));

        Assert.Equal(
            ["[Me 00:00:05] linha um  linha dois fim e fim", "? Quem decide?"],
            view.Lines.Select(l => l.Text));
    }

    [Fact]
    public void DescribesStopped() =>
        Assert.Equal("Captura parada", LiveTranscriptView.Describe(CaptureStatus.Stopped));

    [Fact]
    public void DescribesCapturingWithActiveSources() =>
        Assert.Equal(
            "Capturando: Me, System",
            LiveTranscriptView.Describe(Capturing([AudioSource.System, AudioSource.Me], [])));

    [Fact]
    public void DescribesFailedSourceAndKeepsTheOther() =>
        Assert.Equal(
            "Capturando: Me | Falha: System",
            LiveTranscriptView.Describe(Capturing([AudioSource.Me], [AudioSource.System])));

    [Fact]
    public void DescribesModelMissing() =>
        Assert.Equal("Modelo de transcrição ausente", LiveTranscriptView.Describe(CaptureStatus.ModelMissing));

    [Fact]
    public void DescribesNotReady() =>
        Assert.Equal(
            "Captura não iniciada: Sem microfone",
            LiveTranscriptView.Describe(CaptureStatus.NotReady(["Sem microfone"])));

    [Fact]
    public void DescribesTranscriptionWarning() =>
        Assert.Equal(
            "Capturando: Me, System | Aviso: Falha ao transcrever System",
            LiveTranscriptView.Describe(
                Capturing([AudioSource.Me, AudioSource.System], [], "Falha ao transcrever System")));
}

public class LiveTranscriptViewCountsTests
{
    [Fact]
    public void CountsSpeechAndImprovedSpeech()
    {
        var view = new LiveTranscriptView(DateTimeOffset.UtcNow);
        var meeting = Guid.NewGuid();
        var first = new TranscriptSegment(meeting, AudioSource.System, TimeSpan.FromSeconds(1), "um", isImproved: false);
        var second = new TranscriptSegment(meeting, AudioSource.System, TimeSpan.FromSeconds(5), "dois", isImproved: false);
        view.Add(first);
        view.Add(second);

        Assert.Equal(2, view.SpeechCount);
        Assert.Equal(0, view.ImprovedCount);

        view.Upgrade(new TranscriptSegment(meeting, AudioSource.System, TimeSpan.FromSeconds(1), "Um.", isImproved: true));

        Assert.Equal(1, view.ImprovedCount);
    }
}
