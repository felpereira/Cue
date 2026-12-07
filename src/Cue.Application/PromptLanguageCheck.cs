using Cue.Application.Ports;

namespace Cue.Application;

/// <summary>Every prompt must ask for Brazilian Portuguese, so questions, summaries and corrections come out in it.</summary>
public sealed class PromptLanguageCheck : IReadinessCheck
{
    private static readonly (PromptKind Kind, string File)[] Prompts =
    [
        (PromptKind.Questions, "perguntas.md"),
        (PromptKind.Summary, "resumo.md"),
        (PromptKind.PartialNotes, "notas-parciais.md"),
        (PromptKind.Improvement, "melhoria.md"),
        (PromptKind.Answer, "resposta.md"),
    ];

    private readonly IPromptProvider prompts;

    public PromptLanguageCheck(IPromptProvider prompts) => this.prompts = prompts;

    public Task<IReadOnlyList<string>> CheckAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> problems = Prompts
            .Where(prompt => !prompts.Get(prompt.Kind).Contains("português", StringComparison.OrdinalIgnoreCase))
            .Select(prompt => $"O prompt {prompt.File} não pede português do Brasil")
            .ToList();
        return Task.FromResult(problems);
    }
}
