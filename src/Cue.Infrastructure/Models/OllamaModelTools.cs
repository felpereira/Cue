using System.Net.Http.Json;
using System.Text.Json;
using Cue.Infrastructure.Llm;

namespace Cue.Infrastructure.Models;

/// <summary>Checks and pulls Ollama models. Only loopback: Ollama itself does the internet download.</summary>
public sealed class OllamaModelTools : IDisposable
{
    private readonly HttpClient http;

    public OllamaModelTools(Uri endpoint, HttpMessageHandler? handler = null)
    {
        LoopbackGuard.EnsureLoopback(endpoint);
        http = new HttpClient(handler ?? OllamaClient.CreateDefaultHandler(), disposeHandler: handler is null)
        {
            BaseAddress = endpoint,
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>Null when Ollama answers and the model is downloaded; otherwise what is wrong.</summary>
    public async Task<string?> CheckAsync(string model, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.GetAsync("/api/tags", timeout.Token);
            response.EnsureSuccessStatusCode();
            using var document = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            var installed = document.RootElement.GetProperty("models")
                .EnumerateArray()
                .Select(item => item.GetProperty("name").GetString());
            return installed.Any(name => name == model || (!model.Contains(':') && name == model + ":latest"))
                ? null
                : $"O Ollama está online, mas o modelo {model} não foi baixado.";
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException
            or InvalidOperationException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return "O Ollama não respondeu em localhost. Abra o Ollama e teste de novo.";
        }
    }

    /// <summary>Asks Ollama to pull the model, reporting its status and the percentage when known.</summary>
    /// <exception cref="InvalidOperationException">Ollama is unreachable or reported an error.</exception>
    public async Task PullAsync(string model, IProgress<(string Status, double? Percent)> progress, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/pull") { Content = JsonContent.Create(new { model, stream = true }) };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (root.TryGetProperty("error", out var error))
                {
                    throw new InvalidOperationException(error.GetString() ?? "Erro desconhecido do Ollama.");
                }

                var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? string.Empty : string.Empty;
                double? percent = root.TryGetProperty("total", out var total) && root.TryGetProperty("completed", out var done)
                    && total.TryGetInt64(out var t) && t > 0 && done.TryGetInt64(out var d)
                    ? Math.Clamp(d * 100.0 / t, 0, 100)
                    : null;
                progress.Report((status, percent));
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            throw new InvalidOperationException("O Ollama não respondeu em localhost. Abra o Ollama e tente de novo.", exception);
        }
    }

    public void Dispose() => http.Dispose();
}
