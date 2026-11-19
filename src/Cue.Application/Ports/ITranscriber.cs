namespace Cue.Application.Ports;

public interface ITranscriber
{
    bool IsAvailable { get; }

    Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken);
}
