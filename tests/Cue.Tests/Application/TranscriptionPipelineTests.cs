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
