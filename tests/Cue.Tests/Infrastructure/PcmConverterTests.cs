using Cue.Infrastructure.Audio;
using NAudio.Wave;

namespace Cue.Tests.Infrastructure;

public class PcmConverterTests
{
    private static byte[] StereoSine16(int sampleRate, double seconds, double frequency, short amplitude)
    {
        var frames = (int)(sampleRate * seconds);
        var bytes = new byte[frames * 4];
        for (var i = 0; i < frames; i++)
        {
            var value = (short)(amplitude * Math.Sin(2 * Math.PI * frequency * i / sampleRate));
            BitConverter.GetBytes(value).CopyTo(bytes, i * 4);
            BitConverter.GetBytes(value).CopyTo(bytes, i * 4 + 2);
        }

        return bytes;
    }

    [Fact]
    public void Converts48kStereoTo16kMono16Bit()
    {
        var converter = new PcmConverter(new WaveFormat(48000, 16, 2));
        var input = StereoSine16(48000, 1.0, 440, 10000);

        var output = converter.Convert(input, input.Length);

        Assert.InRange(output.Length, 16000 - 2, 16000 + 2);
        var peak = output.Max(sample => Math.Abs((int)sample));
        Assert.InRange(peak, 9000, 10500);
    }

    [Fact]
    public void ConvertsFloatStereoToMonoByAveragingChannels()
    {
        var converter = new PcmConverter(WaveFormat.CreateIeeeFloatWaveFormat(16000, 2));
        var frames = 16000;
        var bytes = new byte[frames * 8];
        for (var i = 0; i < frames; i++)
        {
            BitConverter.GetBytes(0.5f).CopyTo(bytes, i * 8);
            BitConverter.GetBytes(0.1f).CopyTo(bytes, i * 8 + 4);
        }

        var output = converter.Convert(bytes, bytes.Length);

        Assert.InRange(output.Length, frames - 2, frames + 2);
        var middle = output[output.Length / 2];
        Assert.InRange(middle, (short)(0.3 * 32767) - 400, (short)(0.3 * 32767) + 400);
    }
}
