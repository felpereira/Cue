using Cue.Application.Ports;
using Cue.Infrastructure.Models;

namespace Cue.Infrastructure.Contexts;

/// <summary>The resume and ready answers of the context chosen in the tray menu.</summary>
public sealed class ContextualProfileSource : IProfileSource
{
    private readonly MeetingContexts contexts;
    private readonly GeneralSettings settings;

    public ContextualProfileSource(MeetingContexts contexts, GeneralSettings settings)
    {
        this.contexts = contexts;
        this.settings = settings;
    }

    public PersonalProfile? Read() => contexts.ReadProfile(settings.ContextId);
}
