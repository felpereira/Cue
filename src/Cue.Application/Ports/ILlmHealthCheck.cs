namespace Cue.Application.Ports;

public interface ILlmHealthCheck
{
    /// <summary>Returns null when the LLM is ready, or a short reason in Portuguese when it is not.</summary>
    Task<string?> CheckAsync(CancellationToken cancellationToken);
}
