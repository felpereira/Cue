using Cue.Application.Audio;

namespace Cue.Tests.Application;

public class UtteranceSegmenterTests
{
    private const int SampleRate = 16000;

    private static short[] Tone(double seconds)
    {
        var samples = new short[(int)(seconds * SampleRate)];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / SampleRate));
        }

        return samples;
    }

    private static short[] Silence(double seconds) => new short[(int)(seconds * SampleRate)];

    private static List<Utterance> PushAll(UtteranceSegmenter segmenter, params short[][] parts)
    {
        var result = new List<Utterance>();
        foreach (var part in parts)
        {
            result.AddRange(segmenter.Push(part));
        }

        return result;
    }

    [Fact]
    public void CutsOnSilence()
    {
        var segmenter = new UtteranceSegmenter();

        var utterances = PushAll(segmenter, Tone(1.0), Silence(1.0), Tone(0.5), Silence(1.0));

        Assert.Equal(2, utterances.Count);
        Assert.Equal(TimeSpan.Zero, utterances[0].StartOffset);
        Assert.InRange(utterances[0].Samples.Length, SampleRate, SampleRate + (int)(0.8 * SampleRate));
        Assert.InRange(utterances[1].StartOffset.TotalSeconds, 1.99, 2.01);
    }

    [Fact]
    public void CapsAtFifteenSeconds()
    {
        var segmenter = new UtteranceSegmenter();

        var utterances = PushAll(segmenter, Tone(20.0));
        var rest = segmenter.Flush();

        Assert.Single(utterances);
        Assert.Equal(15 * SampleRate, utterances[0].Samples.Length);
        Assert.Single(rest);
        Assert.Equal(5 * SampleRate, rest[0].Samples.Length);
        Assert.Equal(15.0, rest[0].StartOffset.TotalSeconds, 2);
    }

    [Fact]
    public void DropsSilentChunks()
    {
        var segmenter = new UtteranceSegmenter();

        var utterances = PushAll(segmenter, Silence(5.0));
        utterances.AddRange(segmenter.Flush());

        Assert.Empty(utterances);
    }

    [Fact]
    public void OffsetFollowsArrivalTimeWhenTheDeviceSendsNothingDuringSilence()
    {
        var segmenter = new UtteranceSegmenter();

        var first = segmenter.Push(Tone(1.0), TimeSpan.FromSeconds(1)).ToList();
        first.AddRange(segmenter.Push(Silence(1.0), TimeSpan.FromSeconds(2)));
        var later = segmenter.Push(Tone(1.0), TimeSpan.FromSeconds(61)).ToList();
        later.AddRange(segmenter.Push(Silence(1.0), TimeSpan.FromSeconds(62)));

        Assert.Single(first);
        Assert.Equal(0.0, first[0].StartOffset.TotalSeconds, 1);
        Assert.Single(later);
        Assert.Equal(60.0, later[0].StartOffset.TotalSeconds, 1);
    }
}
