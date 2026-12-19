using Cue.Application.Ports;

namespace Cue.Application;

/// <summary>
/// The accurate model normally, the fast one while question mode is on. A slow transcription running when the mode
/// turns on is dropped and done again with the fast model.
/// </summary>
public sealed class SwitchingTranscriber : ITranscriber, IDisposable
{
    private readonly ITranscriber normal;
    private readonly ITranscriber fast;
    private readonly QuestionMode mode;

    public SwitchingTranscriber(ITranscriber normal, ITranscriber fast, QuestionMode mode)
    {
        this.normal = normal;
        this.fast = fast;
        this.mode = mode;
    }

    public bool IsAvailable => normal.IsAvailable;

    public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
        TranscribeAsync(pcm16kMono, null, cancellationToken);

    public async Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, string? previousText, CancellationToken cancellationToken)
    {
        var interrupt = mode.BackgroundToken;
        if (mode.IsOn)
        {
            return await Preferred().TranscribeAsync(pcm16kMono, previousText, cancellationToken);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, interrupt);
        try
        {
            return await normal.TranscribeAsync(pcm16kMono, previousText, linked.Token);
        }
        catch (OperationCanceledException) when (interrupt.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return await Preferred().TranscribeAsync(pcm16kMono, previousText, cancellationToken);
        }
    }

    public void Dispose()
    {
        (normal as IDisposable)?.Dispose();
        (fast as IDisposable)?.Dispose();
    }

    /// <summary>Without the fast model file, question mode still works with the normal one, only slower.</summary>
    private ITranscriber Preferred() => fast.IsAvailable ? fast : normal;
}
