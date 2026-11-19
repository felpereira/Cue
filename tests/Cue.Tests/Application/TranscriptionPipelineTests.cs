using Cue.Application;
using Cue.Application.Audio;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class TranscriptionPipelineTests
{
    private static Utterance Speech(double offsetSeconds) =>
        new(new short[16000], TimeSpan.FromSeconds(offsetSeconds));

    [Fact]
    public async Task PersistsSegmentWithSourceAndOffset()
    {
        var meetingId = Guid.NewGuid();
        var repository = new InMemoryRepository();
        var pipeline = new TranscriptionPipeline(
            meetingId, new FakeTranscriber(_ => "bom dia"), repository, new ListLogger<TranscriptionPipeline>());
        pipeline.Start();

        pipeline.Enqueue(AudioSource.System, Speech(12));
        await pipeline.CompleteAsync();

        var segment = Assert.Single(repository.Segments);
        Assert.Equal(meetingId, segment.MeetingId);
        Assert.Equal(AudioSource.System, segment.Source);
        Assert.Equal(TimeSpan.FromSeconds(12), segment.StartOffset);
        Assert.Equal("bom dia", segment.Text);
    }

    [Fact]
    public async Task PublishesSegmentAfterPersisting()
    {
        var meetingId = Guid.NewGuid();
        var repository = new InMemoryRepository();
        var feed = new SessionFeed();
        var published = new List<(TranscriptSegment Segment, bool AlreadyPersisted)>();
        feed.SegmentAdded += segment => published.Add((segment, repository.Segments.Contains(segment)));
        var pipeline = new TranscriptionPipeline(
            meetingId, new FakeTranscriber(_ => "bom dia"), repository, new ListLogger<TranscriptionPipeline>(), feed);
        pipeline.Start();

        pipeline.Enqueue(AudioSource.System, Speech(12));
        await pipeline.CompleteAsync();

        var (segment, alreadyPersisted) = Assert.Single(published);
        Assert.True(alreadyPersisted);
        Assert.Equal(meetingId, segment.MeetingId);
        Assert.Equal(AudioSource.System, segment.Source);
        Assert.Equal(TimeSpan.FromSeconds(12), segment.StartOffset);
        Assert.Equal("bom dia", segment.Text);
    }

    [Fact]
    public async Task PublishesWarningWhenTranscriptionFails()
    {
        var repository = new InMemoryRepository();
        var feed = new SessionFeed();
        var statuses = new List<CaptureStatus>();
        feed.StatusChanged += statuses.Add;
        var transcriber = new FakeTranscriber(call => call == 1 ? throw new InvalidOperationException("boom") : "segunda");
        var pipeline = new TranscriptionPipeline(
            Guid.NewGuid(), transcriber, repository, new ListLogger<TranscriptionPipeline>(), feed);
        pipeline.Start();

        pipeline.Enqueue(AudioSource.Me, Speech(0));
        pipeline.Enqueue(AudioSource.Me, Speech(3));
        await pipeline.CompleteAsync();

        Assert.Equal("Falha ao transcrever Me", Assert.Single(statuses).Warning);
        Assert.Equal("segunda", Assert.Single(repository.Segments).Text);
    }

    private static ImprovementChain CreateChain(
        Cue.Application.Ports.ILlmClient llm, InMemoryRepository repository, SessionFeed? feed = null) =>
        new(new SegmentImprover(llm, new ListLogger<SegmentImprover>()), repository, feed, new ListLogger<ImprovementChain>());

    [Fact]
    public async Task PersistsAndPublishesTheRawTextFirstMarkedNotImproved()
    {
        var repository = new InMemoryRepository();
        var feed = new SessionFeed();
        var published = new List<(TranscriptSegment Segment, bool AlreadyPersisted)>();
        feed.SegmentAdded += segment => published.Add((segment, repository.Segments.Contains(segment)));
        var chain = CreateChain(new FakeLlm((_, _) => "O conflito no Irã continua."), repository, feed);
        var pipeline = new TranscriptionPipeline(
            Guid.NewGuid(), new FakeTranscriber(_ => "o conflito no irais continua"), repository,
            new ListLogger<TranscriptionPipeline>(), feed, chain);
        pipeline.Start();

        pipeline.Enqueue(AudioSource.System, Speech(4));
        await pipeline.CompleteAsync();

        var (segment, alreadyPersisted) = Assert.Single(published);
        Assert.True(alreadyPersisted);
        Assert.Equal("o conflito no irais continua", segment.Text);
        Assert.False(segment.IsImproved);
    }

    [Fact]
    public async Task CompletingThePipelineImprovesTheLastUtteranceWithoutAFollowingOne()
    {
        var repository = new InMemoryRepository();
        var llm = new FakeLlm((_, _) => "O conflito no Irã continua.");
        var pipeline = new TranscriptionPipeline(
            Guid.NewGuid(), new FakeTranscriber(_ => "o conflito no irais continua"), repository,
            new ListLogger<TranscriptionPipeline>(), chain: CreateChain(llm, repository));
        pipeline.Start();

        pipeline.Enqueue(AudioSource.System, Speech(4));
        await pipeline.CompleteAsync();

        var segment = Assert.Single(repository.Segments);
        Assert.Equal("O conflito no Irã continua.", segment.Text);
        Assert.True(segment.IsImproved);
        Assert.Equal("o conflito no irais continua", Assert.Single(llm.Requests).User);
    }

    [Fact]
    public async Task KeepsTheOriginalTextMarkedNotImprovedWhenTheLlmFails()
    {
        var repository = new InMemoryRepository();
        var pipeline = new TranscriptionPipeline(
            Guid.NewGuid(), new FakeTranscriber(_ => "o conflito no irais continua"), repository,
            new ListLogger<TranscriptionPipeline>(), chain: CreateChain(FakeLlm.Offline(), repository));
        pipeline.Start();

        pipeline.Enqueue(AudioSource.System, Speech(4));
        await pipeline.CompleteAsync();

        var segment = Assert.Single(repository.Segments);
        Assert.Equal("o conflito no irais continua", segment.Text);
        Assert.False(segment.IsImproved);
    }

    [Fact]
    public async Task SkipsEmptyText()
    {
        var repository = new InMemoryRepository();
        var pipeline = new TranscriptionPipeline(
            Guid.NewGuid(), new FakeTranscriber(_ => "  "), repository, new ListLogger<TranscriptionPipeline>());
        pipeline.Start();

        pipeline.Enqueue(AudioSource.Me, Speech(0));
        await pipeline.CompleteAsync();

        Assert.Empty(repository.Segments);
    }

    [Fact]
    public async Task TranscriberFailureIsLoggedAndPipelineContinues()
    {
        var repository = new InMemoryRepository();
        var logger = new ListLogger<TranscriptionPipeline>();
        var transcriber = new FakeTranscriber(call => call == 1 ? throw new InvalidOperationException("boom") : "segunda");
        var pipeline = new TranscriptionPipeline(Guid.NewGuid(), transcriber, repository, logger);
        pipeline.Start();

        pipeline.Enqueue(AudioSource.Me, Speech(0));
        pipeline.Enqueue(AudioSource.Me, Speech(3));
        await pipeline.CompleteAsync();

        Assert.Equal("segunda", Assert.Single(repository.Segments).Text);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }
}
