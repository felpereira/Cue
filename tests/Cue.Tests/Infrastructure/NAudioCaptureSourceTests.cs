using Cue.Domain;
using Cue.Infrastructure.Audio;
using NAudio.Wave;

namespace Cue.Tests.Infrastructure;

public class NAudioCaptureSourceTests
{
    private sealed class FakeWaveIn : IWaveIn
    {
        public WaveFormat WaveFormat { get; set; } = new(48000, 16, 2);
        public bool Recording { get; private set; }

        public event EventHandler<WaveInEventArgs>? DataAvailable;

        public event EventHandler<StoppedEventArgs>? RecordingStopped;

        public void StartRecording() => Recording = true;

        public void StopRecording()
        {
            Recording = false;
            RecordingStopped?.Invoke(this, new StoppedEventArgs());
        }

        public void Dispose()
        {
        }

        public void Push(byte[] bytes) => DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, bytes.Length));

        public void Crash(Exception exception) => RecordingStopped?.Invoke(this, new StoppedEventArgs(exception));
    }

    private static byte[] SilentStereoSecond()
    {
        return new byte[48000 * 4];
    }

    [Fact]
    public void ForwardsConvertedPcm()
    {
        var device = new FakeWaveIn();
        using var source = new NAudioCaptureSource(AudioSource.System, device);
        var received = new List<short>();
        source.PcmAvailable += pcm => received.AddRange(pcm.ToArray());

        source.Start();
        device.Push(SilentStereoSecond());

        Assert.True(device.Recording);
        Assert.Equal(AudioSource.System, source.Source);
        Assert.InRange(received.Count, 16000 - 2, 16000 + 2);
    }

    [Fact]
    public void RecordingErrorRaisesFailed()
    {
        var device = new FakeWaveIn();
        using var source = new NAudioCaptureSource(AudioSource.Me, device);
        Exception? failure = null;
        source.Failed += exception => failure = exception;
        source.Start();

        device.Crash(new InvalidOperationException("device removed"));

        Assert.Equal("device removed", failure?.Message);
    }

    [Fact]
    public void NormalStopDoesNotRaiseFailed()
    {
        var device = new FakeWaveIn();
        using var source = new NAudioCaptureSource(AudioSource.Me, device);
        var failed = false;
        source.Failed += _ => failed = true;
        source.Start();

        source.Stop();

        Assert.False(failed);
        Assert.False(device.Recording);
    }
}
