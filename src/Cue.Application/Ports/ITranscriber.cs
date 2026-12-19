namespace Cue.Application.Ports;

public interface ITranscriber
{
    bool IsAvailable { get; }

    Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken);

    /// <summary>
    /// Transcribes a piece that continues what <paramref name="previousText"/> already says, so a short piece keeps the
    /// spelling of the terms before it. A transcriber that cannot use it ignores it.
    /// </summary>
    Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, string? previousText, CancellationToken cancellationToken) =>
        TranscribeAsync(pcm16kMono, cancellationToken);
}
