using Cue.Application.Ports;
using Cue.Domain;
using NAudio.Wave;

namespace Cue.Infrastructure.Audio;

/// <summary>Adapts an NAudio capture device to <see cref="IAudioCaptureSource"/> with 16 kHz mono conversion.</summary>
public sealed class NAudioCaptureSource : IAudioCaptureSource
{
    private readonly IWaveIn device;
    private readonly PcmConverter converter;

    public NAudioCaptureSource(AudioSource source, IWaveIn device)
    {
        Source = source;
        this.device = device;
        converter = new PcmConverter(device.WaveFormat);
    }

    public AudioSource Source { get; }

    public event Action<ReadOnlyMemory<short>>? PcmAvailable;

    public event Action<Exception>? Failed;

    public void Start()
    {
        device.DataAvailable += OnDataAvailable;
        device.RecordingStopped += OnRecordingStopped;
        device.StartRecording();
    }

    public void Stop()
    {
        device.StopRecording();
        device.DataAvailable -= OnDataAvailable;
        device.RecordingStopped -= OnRecordingStopped;
    }

    public void Dispose() => device.Dispose();

    private void OnDataAvailable(object? sender, WaveInEventArgs args)
    {
        var pcm = converter.Convert(args.Buffer, args.BytesRecorded);
        if (pcm.Length > 0)
        {
            PcmAvailable?.Invoke(pcm);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        if (args.Exception is not null)
        {
            Failed?.Invoke(args.Exception);
        }
    }
}
