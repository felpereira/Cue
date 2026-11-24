namespace Cue.Application.Audio;

public sealed record Utterance(short[] Samples, TimeSpan StartOffset);

/// <summary>Cuts a 16 kHz mono PCM stream into speech utterances by silence, capped at 15 s.</summary>
public sealed class UtteranceSegmenter
{
    private const int SampleRate = 16000;
    private const int FrameSamples = 320; // 20 ms
    private const int SilenceFramesToCut = 35; // 700 ms
    private const int MaxUtteranceSamples = 15 * SampleRate;
    private const int MinVoicedFrames = 5;
    private const double VoicedRmsThreshold = 500;

    /// <summary>True when the chunk is loud enough to count as speech or sound, by the same rule that starts an utterance.</summary>
    public static bool HasSound(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            return false;
        }

        double sum = 0;
        foreach (var sample in samples)
        {
            sum += (double)sample * sample;
        }

        return Math.Sqrt(sum / samples.Length) >= VoicedRmsThreshold;
    }

    private readonly List<short> pending = new();
    private readonly List<short> utterance = new();
    private long consumedSamples;
    private TimeSpan anchorTime;
    private long anchorSample;
    private TimeSpan utteranceStart;
    private int voicedFrames;
    private int silentFrames;

    /// <param name="samples">PCM 16 kHz mono.</param>
    /// <param name="elapsedAtEnd">Session time at which the last sample arrived; keeps offsets right when the device sends nothing during silence. Null means the stream is continuous.</param>
    public IReadOnlyList<Utterance> Push(ReadOnlyMemory<short> samples, TimeSpan? elapsedAtEnd = null)
    {
        var emitted = new List<Utterance>();
        var firstSampleIndex = consumedSamples + pending.Count;
        var chunkDuration = TimeSpan.FromSeconds((double)samples.Length / SampleRate);
        anchorTime = elapsedAtEnd is { } end
            ? end - chunkDuration
            : TimeSpan.FromSeconds((double)firstSampleIndex / SampleRate);
        anchorSample = firstSampleIndex;
        pending.AddRange(samples.ToArray());

        while (pending.Count >= FrameSamples)
        {
            var frame = pending.GetRange(0, FrameSamples);
            pending.RemoveRange(0, FrameSamples);
            ConsumeFrame(frame, emitted);
            consumedSamples += FrameSamples;
        }

        return emitted;
    }

    public IReadOnlyList<Utterance> Flush()
    {
        var emitted = new List<Utterance>();
        EmitCurrent(emitted);
        pending.Clear();
        return emitted;
    }

    private void ConsumeFrame(List<short> frame, List<Utterance> emitted)
    {
        var isVoiced = ComputeRms(frame) >= VoicedRmsThreshold;

        if (utterance.Count == 0 && !isVoiced)
        {
            return;
        }

        if (utterance.Count == 0)
        {
            var start = anchorTime + TimeSpan.FromSeconds((double)(consumedSamples - anchorSample) / SampleRate);
            utteranceStart = start < TimeSpan.Zero ? TimeSpan.Zero : start;
        }

        utterance.AddRange(frame);
        if (isVoiced)
        {
            voicedFrames++;
            silentFrames = 0;
        }
        else
        {
            silentFrames++;
        }

        if (silentFrames >= SilenceFramesToCut || utterance.Count >= MaxUtteranceSamples)
        {
            EmitCurrent(emitted);
        }
    }

    private void EmitCurrent(List<Utterance> emitted)
    {
        if (voicedFrames >= MinVoicedFrames)
        {
            emitted.Add(new Utterance(utterance.ToArray(), utteranceStart));
        }

        utterance.Clear();
        voicedFrames = 0;
        silentFrames = 0;
    }

    private static double ComputeRms(List<short> frame)
    {
        double sum = 0;
        foreach (var sample in frame)
        {
            sum += (double)sample * sample;
        }

        return Math.Sqrt(sum / frame.Count);
    }
}
