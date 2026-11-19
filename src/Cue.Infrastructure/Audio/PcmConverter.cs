using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Cue.Infrastructure.Audio;

/// <summary>Streams device audio into PCM 16 kHz, mono, 16-bit samples.</summary>
public sealed class PcmConverter
{
    public const int TargetSampleRate = 16000;

    private readonly WaveFormat inputFormat;
    private readonly BufferedWaveProvider monoBuffer;
    private readonly ISampleProvider resampler;

    public PcmConverter(WaveFormat inputFormat)
    {
        this.inputFormat = inputFormat;
        monoBuffer = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(inputFormat.SampleRate, 1))
        {
            ReadFully = false,
            BufferDuration = TimeSpan.FromSeconds(30),
            DiscardOnBufferOverflow = true,
        };
        resampler = new WdlResamplingSampleProvider(monoBuffer.ToSampleProvider(), TargetSampleRate);
    }

    public short[] Convert(byte[] buffer, int byteCount)
    {
        var mono = DownmixToMono(buffer, byteCount);
        var monoBytes = new byte[mono.Length * sizeof(float)];
        Buffer.BlockCopy(mono, 0, monoBytes, 0, monoBytes.Length);
        monoBuffer.AddSamples(monoBytes, 0, monoBytes.Length);

        var output = new List<short>();
        var chunk = new float[4096];
        int read;
        while ((read = resampler.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                output.Add((short)Math.Clamp(chunk[i] * short.MaxValue, short.MinValue, short.MaxValue));
            }
        }

        return output.ToArray();
    }

    private float[] DownmixToMono(byte[] buffer, int byteCount)
    {
        var channels = inputFormat.Channels;
        var isFloat = inputFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        var bytesPerSample = inputFormat.BitsPerSample / 8;
        var frames = byteCount / (bytesPerSample * channels);
        var mono = new float[frames];
        for (var frame = 0; frame < frames; frame++)
        {
            float sum = 0;
            for (var channel = 0; channel < channels; channel++)
            {
                var offset = (frame * channels + channel) * bytesPerSample;
                sum += isFloat
                    ? BitConverter.ToSingle(buffer, offset)
                    : BitConverter.ToInt16(buffer, offset) / 32768f;
            }

            mono[frame] = sum / channels;
        }

        return mono;
    }
}
