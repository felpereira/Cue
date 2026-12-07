using Cue.Application.Audio;

namespace Cue.Tests.Application;

public class QuestionTurnDetectorTests
{
    private readonly QuestionTurnDetector detector = new();
    private readonly List<TurnEvent> events = new();
    private double now;

    private static short[] Sound(double seconds) => Enumerable.Repeat((short)3000, (int)(seconds * 16000)).ToArray();

    private void System(double seconds, bool silent = false)
    {
        foreach (var chunk in Chunks(seconds))
        {
            now += chunk;
            events.AddRange(detector.PushSystem(silent ? new short[(int)(chunk * 16000)] : Sound(chunk), At));
        }
    }

    private void Microphone(double seconds)
    {
        foreach (var chunk in Chunks(seconds))
        {
            now += chunk;
            events.AddRange(detector.PushMicrophone(Sound(chunk), At));
        }
    }

    /// <summary>Time passing with no audio at all, as the Windows loopback does when nothing plays.</summary>
    private void Nothing(double seconds)
    {
        foreach (var chunk in Chunks(seconds))
        {
            now += chunk;
            events.AddRange(detector.Tick(At));
        }
    }

    private TimeSpan At => TimeSpan.FromSeconds(now);

    private static IEnumerable<double> Chunks(double seconds) => Enumerable.Repeat(0.1, (int)Math.Round(seconds * 10));

    private IEnumerable<TurnEventKind> Kinds => events.Select(item => item.Kind);

    [Fact]
    public void APauseWithoutAnyAudioHandsOverTheSpeech()
    {
        System(2);
        Nothing(0.5);

        Assert.Equal([TurnEventKind.SpeechStarted, TurnEventKind.Paused], Kinds);
        var pause = events[1];
        Assert.InRange(pause.Samples.Length, 32000, 33000);
        Assert.Equal(TimeSpan.FromSeconds(2), pause.Voiced);
    }

    [Fact]
    public void APauseOfSilentAudioIsNoticedToo()
    {
        System(1);
        System(0.6, silent: true);

        Assert.Equal([TurnEventKind.SpeechStarted, TurnEventKind.Paused], Kinds);
    }

    [Fact]
    public void SpeechAfterAPauseBelongsToTheSameQuestion()
    {
        System(1);
        Nothing(1);
        System(1);
        Nothing(1);

        Assert.Equal(
            [TurnEventKind.SpeechStarted, TurnEventKind.Paused, TurnEventKind.SpeechStarted, TurnEventKind.Paused], Kinds);
        Assert.Equal(TimeSpan.FromSeconds(2), events[^1].Voiced);
        Assert.True(events[^1].Offset > events[1].Offset);
    }

    [Fact]
    public void AClickCarriesNoSamples()
    {
        System(0.1);
        Nothing(0.5);

        Assert.Empty(events[^1].Samples);
    }

    [Fact]
    public void ALongSpeechIsCutIntoPieces()
    {
        System(11);

        var piece = Assert.Single(events, item => item.Kind == TurnEventKind.Piece);
        Assert.Equal(160000, piece.Samples.Length);
    }

    [Fact]
    public void EightSecondsOfSilenceEndTheQuestion()
    {
        System(2);
        Nothing(7.5);
        Assert.DoesNotContain(TurnEventKind.Closed, Kinds);

        Nothing(1);

        Assert.Equal(TurnEventKind.Closed, events[^1].Kind);
    }

    [Fact]
    public void TheParticipantSpeakingEndsTheQuestion()
    {
        System(2);
        Nothing(1);

        Microphone(1.2);

        Assert.Equal(TurnEventKind.Closed, events[^1].Kind);
    }

    [Fact]
    public void AShortSoundOfTheParticipantDoesNotEndTheQuestion()
    {
        System(2);
        Nothing(1);

        Microphone(0.5);
        Nothing(2);
        Microphone(0.7);

        Assert.DoesNotContain(TurnEventKind.Closed, Kinds);
    }

    [Fact]
    public void TheMicrophoneHearingTheLoudspeakersDoesNotEndTheQuestion()
    {
        for (var i = 0; i < 30; i++)
        {
            System(0.1);
            events.AddRange(detector.PushMicrophone(Sound(0.1), At));
        }

        Assert.DoesNotContain(TurnEventKind.Closed, Kinds);
    }

    [Fact]
    public void FlushHandsOverTheSpeechAndEndsTheQuestion()
    {
        System(1);

        events.AddRange(detector.Flush());

        Assert.Equal([TurnEventKind.SpeechStarted, TurnEventKind.Paused, TurnEventKind.Closed], Kinds);
        Assert.NotEmpty(events[1].Samples);
        Assert.Empty(detector.Flush());
    }
}
