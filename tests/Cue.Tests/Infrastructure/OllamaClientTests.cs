using System.Net;
using System.Text;
using System.Text.Json;
using Cue.Application.Ports;
using Cue.Infrastructure.Llm;

namespace Cue.Tests.Infrastructure;

public class OllamaClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
            this.respond = respond;

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await respond(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new { message = new { role = "assistant", content } }),
            Encoding.UTF8,
            "application/json"),
    };

    private static OllamaClient CreateClient(StubHandler handler, TimeSpan? timeout = null) =>
        new(new Uri("http://localhost:11434"), "llama3.1:8b", handler, timeout ?? TimeSpan.FromSeconds(30));

    [Fact]
    public async Task PostsToChatEndpoint()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Ok("resposta")));

        var answer = await CreateClient(handler).CompleteAsync("sistema", "usuário", CancellationToken.None);

        Assert.Equal("resposta", answer);
        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("http://localhost:11434/api/chat", handler.LastRequest.RequestUri!.ToString());
        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        Assert.Equal("llama3.1:8b", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        var messages = root.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("sistema", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("usuário", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task TimeoutThrowsLlmUnavailable()
    {
        var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return Ok("nunca");
        });

        await Assert.ThrowsAsync<LlmUnavailableException>(() =>
            CreateClient(handler, TimeSpan.FromMilliseconds(50)).CompleteAsync("s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task ConnectionErrorThrowsLlmUnavailable()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("connection refused"));

        await Assert.ThrowsAsync<LlmUnavailableException>(() =>
            CreateClient(handler).CompleteAsync("s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task ErrorStatusThrowsLlmUnavailable()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));

        await Assert.ThrowsAsync<LlmUnavailableException>(() =>
            CreateClient(handler).CompleteAsync("s", "u", CancellationToken.None));
    }

    [Fact]
    public void RemoteEndpointThrowsOnConstruction()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Ok("x")));

        Assert.Throws<ArgumentException>(() =>
            new OllamaClient(new Uri("http://192.168.0.5:11434"), "m", handler, TimeSpan.FromSeconds(30)));
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public void DefaultHandlerFollowsNoRedirectsAndUsesNoProxy()
    {
        using var handler = OllamaClient.CreateDefaultHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
    }
}
