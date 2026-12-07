namespace Cue.Application.Ports;

public interface IStreamingLlmClient
{
    /// <summary>Yields the answer in pieces as the model writes it. Cancelling stops the generation.</summary>
    /// <exception cref="LlmUnavailableException">The model cannot be reached or answered with an error.</exception>
    IAsyncEnumerable<string> StreamAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken);

    /// <summary>Loads the model and reads this start of the prompt, so the next call that begins with it answers sooner.</summary>
    /// <exception cref="LlmUnavailableException">The model cannot be reached or answered with an error.</exception>
    Task PrimeAsync(string systemPrompt, string userPrefix, CancellationToken cancellationToken);
}
