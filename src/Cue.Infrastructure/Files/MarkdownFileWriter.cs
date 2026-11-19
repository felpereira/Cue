using System.Globalization;
using System.Text;
using Cue.Application.Ports;

namespace Cue.Infrastructure.Files;

public sealed class MarkdownFileWriter : ISummaryFileWriter
{
    private readonly string directory;

    public MarkdownFileWriter(string directory) => this.directory = directory;

    public async Task<string> WriteAsync(DateTimeOffset startedAt, string markdown, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var name = startedAt.ToLocalTime().ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture);
        var path = NextFreePath(name);
        await File.WriteAllTextAsync(path, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
        return path;
    }

    private string NextFreePath(string name)
    {
        var path = Path.Combine(directory, $"{name}.md");
        for (var suffix = 2; File.Exists(path); suffix++)
        {
            path = Path.Combine(directory, $"{name}-{suffix}.md");
        }

        return path;
    }
}
