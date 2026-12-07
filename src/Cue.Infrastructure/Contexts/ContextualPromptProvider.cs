using Cue.Application.Ports;
using Cue.Infrastructure.Models;

namespace Cue.Infrastructure.Contexts;

/// <summary>
/// Adds the chosen meeting context to every prompt. The choice is read at each use, so picking another context
/// in the tray menu applies from the next call on. With no context (or an unreadable one) the prompt is unchanged.
/// </summary>
public sealed class ContextualPromptProvider : IPromptProvider
{
    private readonly IPromptProvider inner;
    private readonly MeetingContexts contexts;
    private readonly GeneralSettings settings;

    public ContextualPromptProvider(IPromptProvider inner, MeetingContexts contexts, GeneralSettings settings)
    {
        this.inner = inner;
        this.contexts = contexts;
        this.settings = settings;
    }

    public string Get(PromptKind kind)
    {
        var prompt = inner.Get(kind);
        return contexts.Read(settings.ContextId) is { } context
            ? prompt + "\n\n## Contexto desta reunião\n" + HowToUse(kind) + "\n\n" + context
            : prompt;
    }

    /// <summary>Topic and vocabulary lists must not turn into claims about the participant in an answer.</summary>
    private static string HowToUse(PromptKind kind) => kind == PromptKind.Answer
        ? "O texto abaixo descreve a conversa. Só é fato sobre quem vai responder o que estiver escrito como experiência, "
            + "formação ou opinião dessa pessoa, e isso você usa na resposta. Listas de assuntos, tecnologias e vocabulário "
            + "são apenas temas que podem aparecer, não coisas que ela usa ou já fez. Pedidos de correção de transcrição "
            + "não valem aqui."
        : "Use o contexto abaixo só para entender o assunto, os participantes e o vocabulário. "
            + "Não repita este contexto na resposta e não invente informações a partir dele.";
}
