namespace Cue.Application.Audio;

public enum TurnEventKind
{
    /// <summary>The system sound began, or went on after a pause.</summary>
    SpeechStarted,

    /// <summary>A long stretch without a pause: transcribe it, the speech goes on.</summary>
    Piece,

    /// <summary>A short pause: transcribe what is left (the samples may be empty) and answer.</summary>
    Paused,

    /// <summary>The question is over: the participant started to speak, or nobody did for a while.</summary>
    Closed,
}

/// <param name="Offset">Session time where the samples start.</param>
/// <param name="Voiced">How much of the turn so far carried sound.</param>
/// <param name="LastVoice">Session time of the last sound of the system in this turn.</param>
public sealed record TurnEvent(TurnEventKind Kind, short[] Samples, TimeSpan Offset, TimeSpan Voiced, TimeSpan LastVoice);

/// <summary>
/// Follows one question as it is spoken. Silence is measured on the clock, because the Windows loopback may deliver
/// no audio at all while nothing plays. Not thread safe: one caller feeds it.
/// </summary>
public sealed class QuestionTurnDetector
{
    private const int SampleRate = 16000;
    private const int FrameSamples = 320; // 20 ms
    private const int PreRollSamples = 10 * FrameSamples; // keeps the start of the first word
    private const int MinVoicedFramesPerPiece = 10; // 200 ms
    private const int MaxPieceSamples = 10 * SampleRate;
    private const int MicrophoneFramesToClose = 50; // 1 s of voice

    private static readonly TimeSpan PauseAfter = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan CloseAfter = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan EchoGuard = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MicrophoneGap = TimeSpan.FromMilliseconds(500);

    private readonly List<short> systemPending = new();
    private readonly List<short> microphonePending = new();
    private readonly List<short> preRoll = new();
    private readonly List<short> piece = new();
    private TimeSpan pieceStart;
    private TimeSpan lastSystemVoice;
    private TimeSpan lastMicrophoneVoice;
    private int pieceVoicedFrames;
    private int turnVoicedFrames;
    private int microphoneVoicedFrames;
    private bool isSpeaking;
    private bool isTurnOpen;

    /// <param name="samples">PCM 16 kHz mono of the computer sound.</param>
    /// <param name="at">Session time at which the last sample arrived.</param>
    public IReadOnlyList<TurnEvent> PushSystem(ReadOnlySpan<short> samples, TimeSpan at)
    {
        var events = new List<TurnEvent>();
        Advance(at - DurationOf(samples.Length), events);
        systemPending.AddRange(samples.ToArray());

        while (systemPending.Count >= FrameSamples)
        {
            var frame = systemPending.GetRange(0, FrameSamples).ToArray();
            systemPending.RemoveRange(0, FrameSamples);
            ConsumeSystemFrame(frame, at - DurationOf(systemPending.Count + FrameSamples), at, events);
        }

        return events;
    }

    /// <summary>One second of the participant speaking while the system is silent ends the question.</summary>
    public IReadOnlyList<TurnEvent> PushMicrophone(ReadOnlySpan<short> samples, TimeSpan at)
    {
        var events = new List<TurnEvent>();
        Advance(at - DurationOf(samples.Length), events);

        // With loudspeakers the microphone also hears the question, so sound next to the system's does not count.
        if (!isTurnOpen || isSpeaking || at - lastSystemVoice < EchoGuard)
        {
            microphonePending.Clear();
            microphoneVoicedFrames = 0;
            return events;
        }

        microphonePending.AddRange(samples.ToArray());
        while (microphonePending.Count >= FrameSamples && isTurnOpen)
        {
            var frame = microphonePending.GetRange(0, FrameSamples).ToArray();
            microphonePending.RemoveRange(0, FrameSamples);
            if (!UtteranceSegmenter.HasSound(frame))
            {
                continue;
            }

            if (at - lastMicrophoneVoice > MicrophoneGap)
            {
                microphoneVoicedFrames = 0;
            }

            lastMicrophoneVoice = at;
            if (++microphoneVoicedFrames >= MicrophoneFramesToClose)
            {
                Close(events);
            }
        }

        return events;
    }

    /// <summary>Notices the pause and the end of the question when no audio arrives.</summary>
    public IReadOnlyList<TurnEvent> Tick(TimeSpan now)
    {
        var events = new List<TurnEvent>();
        Advance(now, events);
        return events;
    }

    /// <summary>Ends whatever is open, as when the mode or the capture stops.</summary>
    public IReadOnlyList<TurnEvent> Flush()
    {
        var events = new List<TurnEvent>();
        if (isSpeaking)
        {
            isSpeaking = false;
            events.Add(TakePiece(TurnEventKind.Paused));
        }

        if (isTurnOpen)
        {
            Close(events);
        }

        systemPending.Clear();
        preRoll.Clear();
        return events;
    }

    private static TimeSpan DurationOf(int samples) => TimeSpan.FromSeconds((double)samples / SampleRate);

    private void ConsumeSystemFrame(short[] frame, TimeSpan frameStart, TimeSpan at, List<TurnEvent> events)
    {
        if (UtteranceSegmenter.HasSound(frame))
        {
            lastSystemVoice = at;
            microphoneVoicedFrames = 0;
            if (!isSpeaking)
            {
                StartSpeaking(frameStart, events);
            }

            pieceVoicedFrames++;
            turnVoicedFrames++;
        }

        if (!isSpeaking)
        {
            preRoll.AddRange(frame);
            if (preRoll.Count > PreRollSamples)
            {
                preRoll.RemoveRange(0, preRoll.Count - PreRollSamples);
            }

            return;
        }

        piece.AddRange(frame);
        if (piece.Count >= MaxPieceSamples)
        {
            events.Add(TakePiece(TurnEventKind.Piece));
        }
    }

    private void StartSpeaking(TimeSpan frameStart, List<TurnEvent> events)
    {
        isSpeaking = true;
        if (!isTurnOpen)
        {
            isTurnOpen = true;
            turnVoicedFrames = 0;
        }

        var start = frameStart - DurationOf(preRoll.Count);
        pieceStart = start < TimeSpan.Zero ? TimeSpan.Zero : start;
        piece.AddRange(preRoll);
        preRoll.Clear();
        events.Add(Event(TurnEventKind.SpeechStarted, [], pieceStart));
    }

    private void Advance(TimeSpan now, List<TurnEvent> events)
    {
        if (isSpeaking && now - lastSystemVoice >= PauseAfter)
        {
            isSpeaking = false;
            events.Add(TakePiece(TurnEventKind.Paused));
        }

        if (isTurnOpen && !isSpeaking && now - lastSystemVoice >= CloseAfter)
        {
            Close(events);
        }
    }

    private TurnEvent TakePiece(TurnEventKind kind)
    {
        // A click or a breath is not worth a transcription.
        var samples = pieceVoicedFrames >= MinVoicedFramesPerPiece ? piece.ToArray() : [];
        var taken = Event(kind, samples, pieceStart);
        pieceStart += DurationOf(piece.Count);
        piece.Clear();
        pieceVoicedFrames = 0;
        return taken;
    }

    private void Close(List<TurnEvent> events)
    {
        isTurnOpen = false;
        microphoneVoicedFrames = 0;
        microphonePending.Clear();
        events.Add(Event(TurnEventKind.Closed, [], lastSystemVoice));
    }

    private TurnEvent Event(TurnEventKind kind, short[] samples, TimeSpan offset) =>
        new(kind, samples, offset, DurationOf(turnVoicedFrames * FrameSamples), lastSystemVoice);
}
