using Cue.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>Asks the LLM to fix the writing of one transcribed utterance. It never throws: a failure means "not improved".</summary>
public sealed partial class SegmentImprover
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly ILlmClient llm;
    private readonly ILogger<SegmentImprover> logger;
    private readonly IPromptProvider? prompts;
    private readonly TimeSpan timeout;

    public SegmentImprover(
        ILlmClient llm,
        ILogger<SegmentImprover> logger,
        IPromptProvider? prompts = null,
        TimeSpan? timeout = null)
    {
        this.llm = llm;
        this.logger = logger;
        this.prompts = prompts;
        this.timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>Returns the improved text, or null when the LLM could not improve it.</summary>
    public Task<string?> ImproveAsync(string text, CancellationToken cancellationToken) =>
        ImproveAsync(text, null, null, cancellationToken);

    /// <summary>Improves <paramref name="text"/>; the previous (already improved) and next utterances are context only.</summary>
    public async Task<string?> ImproveAsync(string text, string? previous, string? next, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var prompt = prompts?.Get(PromptKind.Improvement) ?? PromptDefaults.For(PromptKind.Improvement);
            var improved = CleanAnswer(await llm.CompleteAsync(prompt, BuildMessage(text, previous, next), limit.Token));
            if (improved.Length > 0)
            {
                return improved;
            }

            logger.LogWarning("The LLM returned an empty text; the original utterance is kept.");
            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The LLM could not improve an utterance; the original text is kept.");
            return null;
        }
    }

    /// <summary>Drops what the model adds around the text: an invented "[Speaker 00:00:10]" prefix and echoed labels.</summary>
    private static string CleanAnswer(string answer)
    {
        var cleaned = answer.Trim().Trim('"').Trim();
        string previous;
        do
        {
            previous = cleaned;
            cleaned = LeadingNoise().Replace(cleaned, string.Empty).Trim();
        }
        while (cleaned != previous);

        return cleaned;
    }

    [System.Text.RegularExpressions.GeneratedRegex(
        @"^(\[[^\]]*\d{1,2}:\d{2}(:\d{2})?[^\]]*\]\s*|(Fala a corrigir( corrigida)?|Fala corrigida|Corre[çc][ãa]o|Texto corrigido)\s*:\s*)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex LeadingNoise();

    private static string BuildMessage(string text, string? previous, string? next)
    {
        if (previous is null && next is null)
        {
            return text;
        }

        var message = new System.Text.StringBuilder();
        message.AppendLine("Corrija somente a \"Fala a corrigir\". As falas de contexto servem só para entender o assunto e os termos; não as inclua na resposta.");
        message.AppendLine();
        if (previous is not null)
        {
            message.AppendLine($"Fala anterior (já corrigida, só contexto): {previous}");
        }

        message.AppendLine($"Fala a corrigir: {text}");
        if (next is not null)
        {
            message.AppendLine($"Fala seguinte (só contexto): {next}");
        }

        message.AppendLine();
        message.Append("Responda somente com a fala corrigida.");
        return message.ToString();
    }
}
