using Cue.Application;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class SessionFeedTests
{
    private static TranscriptSegment Segment(string text) =>
        new(Guid.NewGuid(), AudioSource.Me, TimeSpan.FromSeconds(5), text);

    [Fact]
    public void HearingIsPerSourceAndFalseUntilSoundArrives()
    {
        var feed = new SessionFeed();
        var window = TimeSpan.FromSeconds(5);

        Assert.False(feed.IsHearing(AudioSource.Me, window));

        feed.NoteSound(AudioSource.Me);

        Assert.True(feed.IsHearing(AudioSource.Me, window));
        Assert.False(feed.IsHearing(AudioSource.System, window));
        Assert.False(feed.IsHearing(AudioSource.Me, TimeSpan.Zero - TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void OnlyLoudChunksCountAsSound()
    {
        Assert.False(Cue.Application.Audio.UtteranceSegmenter.HasSound(new short[320]));
        Assert.False(Cue.Application.Audio.UtteranceSegmenter.HasSound([]));
        Assert.True(Cue.Application.Audio.UtteranceSegmenter.HasSound(Enumerable.Repeat((short)3000, 320).ToArray()));
    }

    [Fact]
    public void ThrowingSubscriberDoesNotAffectPublisherOrOthers()
    {
        var logger = new ListLogger<SessionFeed>();
        var feed = new SessionFeed(logger);
        var received = new List<string>();
        feed.SegmentAdded += _ => throw new InvalidOperationException("window disposed");
        feed.SegmentAdded += segment => received.Add(segment.Text);

        var exception = Record.Exception(() => feed.PublishSegment(Segment("bom dia")));

        Assert.Null(exception);
        Assert.Equal(["bom dia"], received);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public void StatusKeepsLastPublished()
    {
        var feed = new SessionFeed();
        var raised = new List<CaptureStatus>();
        feed.StatusChanged += raised.Add;
        Assert.Equal(CaptureState.Stopped, feed.Status.State);
        var capturing = new CaptureStatus(
            CaptureState.Capturing,
            new HashSet<AudioSource> { AudioSource.Me },
            new HashSet<AudioSource>(),
            null,
            new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero));

        feed.PublishStatus(capturing);

        Assert.Same(capturing, feed.Status);
        Assert.Same(capturing, Assert.Single(raised));
    }

    [Fact]
    public void WarningKeepsTheFailedSourcesPublishedBeforeIt()
    {
        var feed = new SessionFeed();
        feed.PublishStatus(new CaptureStatus(
            CaptureState.Capturing,
            new HashSet<AudioSource> { AudioSource.System },
            new HashSet<AudioSource> { AudioSource.Me },
            null,
            null));

        feed.PublishWarning("Falha ao transcrever System");

        Assert.Equal([AudioSource.Me], feed.Status.FailedSources);
        Assert.Equal("Falha ao transcrever System", feed.Status.Warning);
    }

    [Fact]
    public void DoesNotReplayEventsToLateSubscriber()
    {
        var feed = new SessionFeed();
        feed.PublishSegment(Segment("antes"));
        feed.PublishQuestion(new SuggestedQuestion(Guid.NewGuid(), "Quem decide?", DateTimeOffset.UtcNow));
        var segments = new List<TranscriptSegment>();
        var questions = new List<SuggestedQuestion>();

        feed.SegmentAdded += segments.Add;
        feed.QuestionAdded += questions.Add;

        Assert.Empty(segments);
        Assert.Empty(questions);
    }
}
