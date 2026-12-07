using Cue.Application.Ports;

namespace Cue.Infrastructure.Llm;

/// <summary>Stands in when the configured LLM endpoint is rejected, so the app degrades instead of failing.</summary>
public sealed class UnavailableLlmClient : ILlmClient, IStreamingLlmClient, ILlmHealthCheck
{
    private readonly string reason;

    public UnavailableLlmClient(string reason) => this.reason = reason;

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken) =>
        throw new LlmUnavailableException(reason);

    public IAsyncEnumerable<string> StreamAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken) =>
        throw new LlmUnavailableException(reason);

    public Task PrimeAsync(string systemPrompt, string userPrefix, CancellationToken cancellationToken) =>
        throw new LlmUnavailableException(reason);

    public Task<string?> CheckAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(reason);
}
