using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Cue.Application.Ports;

namespace Cue.Infrastructure.Llm;

/// <summary>Talks to a local Ollama server. The endpoint must be loopback or construction fails.</summary>
public sealed class OllamaClient : ILlmClient, IStreamingLlmClient, ILlmHealthCheck, IDisposable
{
    // The answers keep the model loaded between questions, and stay short enough to be read aloud.
    private const string KeepLoaded = "30m";
    private const int MaxAnswerTokens = 250;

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

    public async IAsyncEnumerable<string> StreamAsync(
        string systemPrompt, string userPrompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await SendChatAsync(systemPrompt, userPrompt, stream: true, MaxAnswerTokens, cancellationToken);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));

        while (true)
        {
            var (piece, done) = await ReadPieceAsync(reader, cancellationToken);
            if (piece.Length > 0)
            {
                yield return piece;
            }

            if (done)
            {
                yield break;
            }
        }
    }

    /// <summary>Asks for a single token: what matters is that the model loads and keeps the start of the prompt.</summary>
    public async Task PrimeAsync(string systemPrompt, string userPrefix, CancellationToken cancellationToken)
    {
        using var response = await SendChatAsync(systemPrompt, userPrefix, stream: false, 1, cancellationToken);
    }

    // No context size or other loading option here: changing one would make Ollama reload the model.
    private async Task<HttpResponseMessage> SendChatAsync(
        string systemPrompt, string userPrompt, bool stream, int maxTokens, CancellationToken cancellationToken)
    {
        var body = new
        {
            model,
            stream,
            keep_alive = KeepLoaded,
            // A low temperature keeps the answer close to what the prompt asks, with fewer inventions.
            options = new { num_predict = maxTokens, temperature = 0.3 },
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat") { Content = JsonContent.Create(body) };
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            return response;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            throw new LlmUnavailableException("The local LLM could not be reached or answered with an error.", exception);
        }
    }

    /// <summary>One line of the stream: a piece of the answer and whether it was the last.</summary>
    private static async Task<(string Piece, bool Done)> ReadPieceAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            var line = await reader.ReadLineAsync(cancellationToken)
                ?? throw new LlmUnavailableException("The local LLM closed the answer before finishing it.");
            if (line.Length == 0)
            {
                return (string.Empty, false);
            }

            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out var error))
            {
                throw new LlmUnavailableException($"The local LLM answered with an error: {error}");
            }

            var piece = root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)
                ? content.GetString() ?? string.Empty
                : string.Empty;
            return (piece, root.TryGetProperty("done", out var done) && done.GetBoolean());
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            throw new LlmUnavailableException("The answer of the local LLM was interrupted or unreadable.", exception);
        }
    }

    /// <summary>Lists the local models: the server must answer and the configured model must be downloaded.</summary>
    public async Task<string?> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync("/api/tags", cancellationToken);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var installed = document.RootElement.GetProperty("models")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString())
                .ToList();
            return installed.Any(name => IsConfiguredModel(name))
                ? null
                : $"O modelo {model} não está baixado no Ollama (rode: ollama pull {model})";
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException
            or InvalidOperationException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return "O Ollama não respondeu em localhost";
        }
    }

    private bool IsConfiguredModel(string? name) =>
        name == model || (!model.Contains(':') && name == model + ":latest");

    public void Dispose() => http.Dispose();
}
