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

    private readonly List<short> pending = new();
    private readonly List<short> utterance = new();
    private long consumedSamples;
    private long utteranceStart;
    private int voicedFrames;
    private int silentFrames;

    public IReadOnlyList<Utterance> Push(ReadOnlyMemory<short> samples)
    {
        var emitted = new List<Utterance>();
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
            utteranceStart = consumedSamples;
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
            var offset = TimeSpan.FromSeconds((double)utteranceStart / SampleRate);
            emitted.Add(new Utterance(utterance.ToArray(), offset));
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
