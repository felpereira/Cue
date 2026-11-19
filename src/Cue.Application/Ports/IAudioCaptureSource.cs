using Cue.Domain;

namespace Cue.Application.Ports;

/// <summary>Delivers PCM 16 kHz, mono, 16-bit samples from one audio origin.</summary>
public interface IAudioCaptureSource : IDisposable
{
    AudioSource Source { get; }

    event Action<ReadOnlyMemory<short>>? PcmAvailable;

    event Action<Exception>? Failed;

    void Start();

    void Stop();
}
