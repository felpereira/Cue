namespace Cue.Infrastructure.Models;

public enum ModelTier
{
    Simple,
    Medium,
    Advanced,
}

/// <summary>A Whisper model (ggml file) the user can choose. RAM is an estimate while transcribing.</summary>
public sealed record WhisperProfile(ModelTier Tier, string Label, string FileName, double RamGb, string DownloadUrl);

/// <summary>An Ollama model the user can choose. RAM is an estimate with the context the summaries need.</summary>
public sealed record LlmProfile(ModelTier Tier, string Label, string OllamaModel, double RamGb);

/// <summary>
/// The three Whisper and three LLM profiles. Any Whisper plus any LLM fits in 16 GB of free RAM
/// (worst case: advanced + advanced = 3.0 + 10.5 = 13.5 GB).
/// </summary>
public static class ModelCatalog
{
    public const double RamBudgetGb = 16;

    public static IReadOnlyList<WhisperProfile> Whisper { get; } =
    [
        new(ModelTier.Simple, "Simples: base", "ggml-base.bin", 0.5,
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin"),
        new(ModelTier.Medium, "Médio: small", "ggml-small.bin", 1.0,
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.bin"),
        new(ModelTier.Advanced, "Avançado: large-v3-turbo", "ggml-large-v3-turbo.bin", 3.0,
            "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo.bin"),
    ];

    public static IReadOnlyList<LlmProfile> Llm { get; } =
    [
        new(ModelTier.Simple, "Simples: Llama 3.2 3B", "llama3.2:3b", 3.0),
        new(ModelTier.Medium, "Médio: Llama 3.1 8B", "llama3.1:8b", 6.5),
        new(ModelTier.Advanced, "Avançado: Qwen 2.5 14B", "qwen2.5:14b", 10.5),
    ];

    /// <summary>The profiles that match the previous defaults (ggml-base.bin and llama3.1:8b).</summary>
    public static WhisperProfile DefaultWhisper => Whisper[0];

    public static LlmProfile DefaultLlm => Llm[1];

    public static WhisperProfile? FindWhisper(ModelTier? tier) => Whisper.FirstOrDefault(p => p.Tier == tier);

    public static LlmProfile? FindLlm(ModelTier? tier) => Llm.FirstOrDefault(p => p.Tier == tier);

    public static double TotalRamGb(WhisperProfile whisper, LlmProfile llm) => whisper.RamGb + llm.RamGb;
}
