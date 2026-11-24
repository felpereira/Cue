using Cue.Application.Ports;
using Cue.Domain;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Cue.Infrastructure.Audio;

/// <summary>Creates the two WASAPI sources. Device access happens on Start, never at creation.</summary>
public static class CaptureSources
{
    public static IAudioCaptureSource CreateMicrophone(MicrophoneSettings settings) =>
        new DeferredCaptureSource(AudioSource.Me, () =>
            new NAudioCaptureSource(AudioSource.Me, new WasapiCapture(AudioDevices.OpenMicrophone(settings.DeviceId))));

    public static IAudioCaptureSource CreateLoopback() =>
        new DeferredCaptureSource(AudioSource.System, () => new NAudioCaptureSource(AudioSource.System, new WasapiLoopbackCapture()));
}

/// <summary>Builds the real source on Start so a missing device fails there, where the session handles it.</summary>
public sealed class DeferredCaptureSource : IAudioCaptureSource
{
    private readonly Func<IAudioCaptureSource> factory;
    private IAudioCaptureSource? inner;

    public DeferredCaptureSource(AudioSource source, Func<IAudioCaptureSource> factory)
    {
        Source = source;
        this.factory = factory;
    }

    public AudioSource Source { get; }

    public event Action<ReadOnlyMemory<short>>? PcmAvailable;

    public event Action<Exception>? Failed;

    public void Start()
    {
        inner?.Dispose();
        inner = factory();
        inner.PcmAvailable += pcm => PcmAvailable?.Invoke(pcm);
        inner.Failed += exception => Failed?.Invoke(exception);
        inner.Start();
    }

    public void Stop()
    {
        inner?.Stop();
        inner?.Dispose();
        inner = null;
    }

    public void Dispose() => inner?.Dispose();
}
