using Cue.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>Asks the LLM to fix the writing of one transcribed utterance. It never throws: a failure means "not improved".</summary>
public sealed class SegmentImprover
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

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
    public async Task<string?> ImproveAsync(string text, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var prompt = prompts?.Get(PromptKind.Improvement) ?? PromptDefaults.For(PromptKind.Improvement);
            var improved = (await llm.CompleteAsync(prompt, text, limit.Token)).Trim();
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
}
