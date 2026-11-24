using Whisper.net;

namespace Cue.Infrastructure.Models;

/// <summary>
/// Downloads and tests Whisper model files. The download is the only outbound connection Cue makes,
/// it only happens when the user clicks the button, and only to the Hugging Face address in the catalog.
/// </summary>
public sealed class WhisperModelTools
{
    private readonly HttpMessageHandler? handler;

    public WhisperModelTools(HttpMessageHandler? handler = null) => this.handler = handler;

    public static string PathFor(string directory, WhisperProfile profile) => Path.Combine(directory, profile.FileName);

    public async Task DownloadAsync(
        WhisperProfile profile, string directory, IProgress<(long Done, long? Total)> progress, CancellationToken cancellationToken)
    {
        var url = new Uri(profile.DownloadUrl);
        if (url.Scheme != Uri.UriSchemeHttps || !url.Host.Equals("huggingface.co", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Endereço de download não permitido.");
        }

        Directory.CreateDirectory(directory);
        var target = PathFor(directory, profile);
        var partial = target + ".part";
        try
        {
            using var http = new HttpClient(handler ?? new SocketsHttpHandler { UseProxy = false }, disposeHandler: handler is null)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    done += read;
                    progress.Report((done, total));
                }
            }

            File.Move(partial, target, overwrite: true);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Não foi possível baixar {profile.FileName}: {exception.Message}", exception);
        }
        finally
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A leftover .part file is harmless.
            }
        }
    }

    /// <summary>Null when the file exists and Whisper can load it; otherwise what is wrong.</summary>
    public Task<string?> CheckAsync(WhisperProfile profile, string directory, CancellationToken cancellationToken) =>
        Task.Run<string?>(() =>
        {
            var path = PathFor(directory, profile);
            if (!File.Exists(path))
            {
                return $"O arquivo {profile.FileName} não está em {directory}. Use Baixar.";
            }

            try
            {
                using var factory = WhisperFactory.FromPath(path);
                using var processor = factory.CreateBuilder().WithLanguage("pt").Build();
                return null;
            }
            catch (Exception)
            {
                return $"O arquivo {profile.FileName} existe, mas o Whisper não conseguiu carregá-lo (incompleto ou corrompido). Baixe de novo.";
            }
        }, cancellationToken);
}
