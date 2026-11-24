using System.Net;
using System.Text;
using Cue.Infrastructure.Models;

namespace Cue.Tests.Infrastructure;

public class ModelToolsTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> respond;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => this.respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string TempDirectory() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void OllamaToolsRejectANonLoopbackEndpoint() =>
        Assert.Throws<ArgumentException>(() => new OllamaModelTools(new Uri("http://example.com:11434")));

    [Fact]
    public async Task CheckIsOkWhenTheModelIsInstalled()
    {
        using var tools = new OllamaModelTools(
            new Uri("http://localhost:11434"), new StubHandler(_ => Json("""{"models":[{"name":"llama3.1:8b"}]}""")));

        Assert.Null(await tools.CheckAsync("llama3.1:8b", CancellationToken.None));
    }

    [Fact]
    public async Task CheckReportsAMissingModel()
    {
        using var tools = new OllamaModelTools(
            new Uri("http://localhost:11434"), new StubHandler(_ => Json("""{"models":[{"name":"llama3.1:8b"}]}""")));

        var problem = await tools.CheckAsync("qwen2.5:14b", CancellationToken.None);

        Assert.Contains("qwen2.5:14b", problem);
    }

    [Fact]
    public async Task CheckReportsOllamaOffline()
    {
        using var tools = new OllamaModelTools(
            new Uri("http://localhost:11434"), new StubHandler(_ => throw new HttpRequestException("down")));

        Assert.Contains("não respondeu", await tools.CheckAsync("llama3.1:8b", CancellationToken.None));
    }

    [Fact]
    public async Task PullReportsProgressAndStopsOnError()
    {
        var ok = "{\"status\":\"pulling\",\"total\":200,\"completed\":50}\n{\"status\":\"success\"}\n";
        using var tools = new OllamaModelTools(new Uri("http://localhost:11434"), new StubHandler(_ => Json(ok)));
        var reports = new List<(string Status, double? Percent)>();

        await tools.PullAsync("llama3.2:3b", new SyncProgress<(string, double?)>(reports.Add), CancellationToken.None);

        Assert.Equal(25, reports[0].Percent);
        Assert.Equal("success", reports[1].Status);

        using var failing = new OllamaModelTools(
            new Uri("http://localhost:11434"), new StubHandler(_ => Json("{\"error\":\"model not found\"}\n")));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => failing.PullAsync("x", new SyncProgress<(string, double?)>(_ => { }), CancellationToken.None));
        Assert.Equal("model not found", exception.Message);
    }

    [Fact]
    public async Task WhisperCheckAsksToDownloadWhenTheFileIsMissing()
    {
        var problem = await new WhisperModelTools().CheckAsync(ModelCatalog.Whisper[0], TempDirectory(), CancellationToken.None);

        Assert.Contains("Baixar", problem);
    }

    [Fact]
    public async Task WhisperCheckRejectsACorruptFile()
    {
        var directory = TempDirectory();
        Directory.CreateDirectory(directory);
        File.WriteAllText(WhisperModelTools.PathFor(directory, ModelCatalog.Whisper[0]), "not a model");

        var problem = await new WhisperModelTools().CheckAsync(ModelCatalog.Whisper[0], directory, CancellationToken.None);

        Assert.NotNull(problem);
    }

    [Fact]
    public async Task WhisperDownloadWritesTheFileAndLeavesNoPartialFile()
    {
        var directory = TempDirectory();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[1000]) });
        var profile = ModelCatalog.Whisper[0];

        await new WhisperModelTools(handler).DownloadAsync(profile, directory, new SyncProgress<(long, long?)>(_ => { }), CancellationToken.None);

        Assert.Equal(1000, new FileInfo(WhisperModelTools.PathFor(directory, profile)).Length);
        Assert.Empty(Directory.GetFiles(directory, "*.part"));
    }

    [Fact]
    public async Task WhisperDownloadFailureLeavesNoFile()
    {
        var directory = TempDirectory();
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var profile = ModelCatalog.Whisper[0];

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new WhisperModelTools(handler).DownloadAsync(profile, directory, new SyncProgress<(long, long?)>(_ => { }), CancellationToken.None));

        Assert.Empty(Directory.GetFiles(directory));
    }

    [Fact]
    public void EveryDownloadUrlIsHttpsOnHuggingFace()
    {
        Assert.All(ModelCatalog.Whisper, p =>
        {
            var url = new Uri(p.DownloadUrl);
            Assert.Equal("https", url.Scheme);
            Assert.Equal("huggingface.co", url.Host);
            Assert.EndsWith(p.FileName, url.AbsolutePath);
        });
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> handler;

        public SyncProgress(Action<T> handler) => this.handler = handler;

        public void Report(T value) => handler(value);
    }
}
