using Cue.Infrastructure.Transcription;
using Cue.Tests.Application;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Infrastructure;

public class WhisperTranscriberTests
{
    [Fact]
    public async Task MissingModelIsUnavailable()
    {
        var logger = new ListLogger<WhisperTranscriber>();

        using var transcriber = new WhisperTranscriber(@"C:\does-not-exist\model.bin", logger);

        Assert.False(transcriber.IsAvailable);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Equal(string.Empty, await transcriber.TranscribeAsync(new short[1600], CancellationToken.None));
    }

    [Fact]
    public void CorruptModelFileIsUnavailableWithoutThrowing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cue-bad-{Guid.NewGuid():N}.bin");
        File.WriteAllText(path, "not a ggml model");
        try
        {
            var logger = new ListLogger<WhisperTranscriber>();

            using var transcriber = new WhisperTranscriber(path, logger);

            Assert.False(transcriber.IsAvailable);
            Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
