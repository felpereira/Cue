using Cue.Infrastructure.Files;

namespace Cue.Tests.Infrastructure;

public sealed class MarkdownFileWriterTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"cue-md-{Guid.NewGuid():N}", "Cue");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(directory)!, recursive: true);

    [Fact]
    public async Task WritesTimestampedFile()
    {
        var writer = new MarkdownFileWriter(directory);
        var startedAt = new DateTimeOffset(2026, 11, 19, 14, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 19)));

        var path = await writer.WriteAsync(startedAt, "## Contexto\n\nolá", CancellationToken.None);

        Assert.Equal(Path.Combine(directory, "2026-11-19_1405.md"), path);
        Assert.Equal("## Contexto\n\nolá", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task SameMinuteDoesNotOverwriteTheEarlierFile()
    {
        var writer = new MarkdownFileWriter(directory);
        var startedAt = new DateTimeOffset(2026, 11, 19, 14, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 19)));

        var first = await writer.WriteAsync(startedAt, "primeiro", CancellationToken.None);
        var second = await writer.WriteAsync(startedAt, "segundo", CancellationToken.None);

        Assert.NotEqual(first, second);
        Assert.Equal("primeiro", await File.ReadAllTextAsync(first));
        Assert.Equal("segundo", await File.ReadAllTextAsync(second));
    }
}
