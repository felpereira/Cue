using Cue.Infrastructure.Llm;

namespace Cue.Tests.Infrastructure;

public class LoopbackGuardTests
{
    [Theory]
    [InlineData("http://localhost:11434")]
    [InlineData("http://127.0.0.1:11434")]
    [InlineData("http://[::1]:11434")]
    public void AcceptsLoopbackHosts(string endpoint)
    {
        var exception = Record.Exception(() => LoopbackGuard.EnsureLoopback(new Uri(endpoint)));

        Assert.Null(exception);
    }

    [Theory]
    [InlineData("http://192.168.0.5:11434")]
    [InlineData("http://example.com")]
    [InlineData("http://0.0.0.0:11434")]
    [InlineData("https://localhost.evil.com")]
    public void RejectsRemoteHost(string endpoint)
    {
        Assert.Throws<ArgumentException>(() => LoopbackGuard.EnsureLoopback(new Uri(endpoint)));
    }
}
