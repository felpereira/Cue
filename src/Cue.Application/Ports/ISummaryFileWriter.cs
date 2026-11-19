namespace Cue.Application.Ports;

public interface ISummaryFileWriter
{
    /// <returns>The full path of the written file.</returns>
    Task<string> WriteAsync(DateTimeOffset startedAt, string markdown, CancellationToken cancellationToken);
}
