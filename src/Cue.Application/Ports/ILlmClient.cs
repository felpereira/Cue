namespace Cue.Application.Ports;

public interface ILlmClient
{
    /// <exception cref="LlmUnavailableException">The model cannot be reached or timed out.</exception>
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken);
}
