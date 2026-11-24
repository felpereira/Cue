using Cue.Application;
using Cue.Domain;
using Cue.Infrastructure.Models;

namespace Cue.Host;

/// <summary>Describes, for the live window, which options are in effect right now.</summary>
public sealed class ActiveOptions
{
    private readonly string whisperFile;
    private readonly string llmModel;
    private readonly Func<(string Whisper, string Llm)> savedChoice;
    private readonly GeneralSettings general;
    private readonly int defaultIntervalSeconds;
    private readonly TranscriptDisplayMode display;
    private readonly Func<string?>? contextTitle;

    /// <param name="whisperFile">The Whisper file loaded at startup.</param>
    /// <param name="llmModel">The Ollama model in use since startup.</param>
    /// <param name="savedChoice">The Whisper file and LLM the models screen saved now (they apply after a restart).</param>
    public ActiveOptions(
        string whisperFile,
        string llmModel,
        Func<(string Whisper, string Llm)> savedChoice,
        GeneralSettings general,
        int defaultIntervalSeconds,
        TranscriptDisplayMode display,
        Func<string?>? contextTitle = null)
    {
        this.contextTitle = contextTitle;
        this.whisperFile = whisperFile;
        this.llmModel = llmModel;
        this.savedChoice = savedChoice;
        this.general = general;
        this.defaultIntervalSeconds = defaultIntervalSeconds;
        this.display = display;
    }

    public string Describe(int speechCount, int improvedCount)
    {
        var saved = savedChoice();
        var restart = saved.Whisper != whisperFile || saved.Llm != llmModel ? " | Modelos novos valem depois de reiniciar o Cue" : string.Empty;

        var improvement = speechCount switch
        {
            0 => "Melhoria das falas (LLM): ativa",
            >= 4 when improvedCount == 0 => $"Melhoria das falas (LLM): ativa, mas nenhuma fala melhorada ainda ({speechCount}): confira o Ollama",
            _ => $"Melhoria das falas (LLM): ativa, {improvedCount} de {speechCount} melhoradas",
        };

        var questions = general.QuestionsEnabled
            ? $"Perguntas: a cada {general.IntervalSeconds ?? defaultIntervalSeconds} s"
            : "Perguntas: desligadas (só gravação)";
        var shown = display == TranscriptDisplayMode.Both ? "original e melhorada" : "só melhorada";

        var context = contextTitle?.Invoke() is { } title ? $"Contexto: {title}" : "Contexto: nenhum";
        return $"Whisper: {whisperFile} | LLM: {llmModel} | {context}\n{improvement} | Exibição: {shown} | {questions}{restart}";
    }
}
