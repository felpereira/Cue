using Cue.Application.Ports;
using Cue.Infrastructure.Models;

namespace Cue.Infrastructure.Contexts;

/// <summary>
/// The resume and ready answers used in question mode: the file chosen in the tray menu under "Currículo", or, when none
/// was chosen, the one of the meeting context.
/// </summary>
public sealed class ContextualProfileSource : IProfileSource
{
    private readonly MeetingContexts contexts;
    private readonly GeneralSettings settings;

    public ContextualProfileSource(MeetingContexts contexts, GeneralSettings settings)
    {
        this.contexts = contexts;
        this.settings = settings;
    }

    public PersonalProfile? Read() => contexts.ReadProfile(contexts.ResolveProfileId(settings.ProfileId, settings.ContextId));

    /// <summary>What the answer window says about the resume in use, so a missing one is noticed before the first question.</summary>
    public string Describe()
    {
        if (contexts.TitleOfFile(contexts.ResolveProfileId(settings.ProfileId, settings.ContextId)) is { } title)
        {
            return $"Currículo: {title}";
        }

        var other = contexts.List().FirstOrDefault(context => context.HasProfile);
        return other is null
            ? "Sem currículo. Cole o seu em um contexto (menu da bandeja, Contexto da reunião)."
            : $"Sem currículo. \"{other.Title}\" tem um: escolha em Currículo, no menu da bandeja.";
    }
}
