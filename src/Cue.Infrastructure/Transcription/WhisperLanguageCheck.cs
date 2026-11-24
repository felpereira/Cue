using Cue.Application.Ports;

namespace Cue.Infrastructure.Transcription;

/// <summary>Transcription runs in Portuguese, so an English-only Whisper model (".en") cannot be used.</summary>
public sealed class WhisperLanguageCheck : IReadinessCheck
{
    private readonly string modelPath;

    public WhisperLanguageCheck(string modelPath) => this.modelPath = modelPath;

    public Task<IReadOnlyList<string>> CheckAsync(CancellationToken cancellationToken)
    {
        var name = Path.GetFileNameWithoutExtension(modelPath);
        IReadOnlyList<string> problems = name.EndsWith(".en", StringComparison.OrdinalIgnoreCase)
            ? [$"O modelo do Whisper ({Path.GetFileName(modelPath)}) é só em inglês; use um modelo multilíngue, como ggml-base.bin"]
            : [];
        return Task.FromResult(problems);
    }
}
