using Cue.Infrastructure.Logging;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Infrastructure;

public sealed class FileLoggerProviderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"cue-log-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void WritesLogLine()
    {
        using var provider = new FileLoggerProvider(Path.Combine(root, "logs"));
        var logger = provider.CreateLogger("Cue.Test");

        logger.LogError(new InvalidOperationException("boom"), "Falha ao capturar {Source}", "Me");

        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "logs"), "cue-*.log"));
        var content = File.ReadAllText(file);
        Assert.Contains("[Error] Cue.Test: Falha ao capturar Me", content);
        Assert.Contains("InvalidOperationException: boom", content);
    }

    [Fact]
    public void UnwritableFolderDoesNotThrow()
    {
        Directory.CreateDirectory(root);
        var blocker = Path.Combine(root, "blocker");
        File.WriteAllText(blocker, "this is a file, not a folder");
        using var provider = new FileLoggerProvider(Path.Combine(blocker, "logs"));
        var logger = provider.CreateLogger("Cue.Test");

        var exception = Record.Exception(() => logger.LogInformation("ainda vivo"));

        Assert.Null(exception);
    }
}
