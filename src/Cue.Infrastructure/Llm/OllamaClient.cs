using System.Net.Http.Json;
using System.Text.Json;
using Cue.Application.Ports;

namespace Cue.Infrastructure.Llm;

/// <summary>Talks to a local Ollama server. The endpoint must be loopback or construction fails.</summary>
public sealed class OllamaClient : ILlmClient, IDisposable
{
    private readonly HttpClient http;
    private readonly string model;

    public OllamaClient(Uri endpoint, string model, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        LoopbackGuard.EnsureLoopback(endpoint);
        this.model = model;
        http = new HttpClient(handler ?? CreateDefaultHandler(), disposeHandler: handler is null)
        {
            BaseAddress = endpoint,
            Timeout = timeout ?? TimeSpan.FromMinutes(5),
        };
    }

    /// <summary>No redirects and no system proxy: a loopback answer can never send traffic elsewhere.</summary>
    public static SocketsHttpHandler CreateDefaultHandler() =>
        new() { AllowAutoRedirect = false, UseProxy = false };

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        var request = new
        {
            model,
            stream = false,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };

        try
        {
            using var response = await http.PostAsJsonAsync("/api/chat", request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return document.RootElement.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException
            or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new LlmUnavailableException("The local LLM could not be reached or answered with an error.", exception);
        }
    }

    public void Dispose() => http.Dispose();
}
