using System.Text;
using Cue.Application.Ports;
using Microsoft.Extensions.Logging;
using Whisper.net;

namespace Cue.Infrastructure.Transcription;

/// <summary>Local Whisper transcription in Brazilian Portuguese. Missing model or runtime means unavailable, never a crash.</summary>
public sealed class WhisperTranscriber : ITranscriber, IDisposable
{
    private readonly SemaphoreSlim processorLock = new(1, 1);
    private readonly WhisperFactory? factory;
    private readonly WhisperProcessor? processor;

    public WhisperTranscriber(string modelPath, ILogger<WhisperTranscriber> logger)
    {
        if (!File.Exists(modelPath))
        {
            logger.LogError("Whisper model not found at {ModelPath}.", modelPath);
            return;
        }

        try
        {
            factory = WhisperFactory.FromPath(modelPath);
            processor = factory.CreateBuilder().WithLanguage("pt").Build();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Whisper model or runtime could not be loaded from {ModelPath}.", modelPath);
            processor?.Dispose();
            factory?.Dispose();
            processor = null;
            factory = null;
        }
    }

    public bool IsAvailable => processor is not null;

    public async Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken)
    {
        if (processor is null)
        {
            return string.Empty;
        }

        var samples = new float[pcm16kMono.Length];
        var span = pcm16kMono.Span;
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = span[i] / 32768f;
        }

        await processorLock.WaitAsync(cancellationToken);
        try
        {
            var text = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(samples, cancellationToken))
            {
                text.Append(segment.Text);
            }

            return text.ToString().Trim();
        }
        finally
        {
            processorLock.Release();
        }
    }

    public void Dispose()
    {
        processor?.Dispose();
        factory?.Dispose();
        processorLock.Dispose();
    }
}
