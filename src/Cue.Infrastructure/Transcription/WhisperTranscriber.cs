using System.Text;
using Cue.Application.Ports;
using Microsoft.Extensions.Logging;
using Whisper.net;

namespace Cue.Infrastructure.Transcription;

/// <summary>Local Whisper transcription in Brazilian Portuguese. Missing model or runtime means unavailable, never a crash.</summary>
public sealed class WhisperTranscriber : ITranscriber, IDisposable
{
    private readonly SemaphoreSlim processorLock = new(1, 1);
    private readonly string modelPath;
    private readonly ILogger<WhisperTranscriber> logger;
    private readonly object loadLock = new();
    private WhisperFactory? factory;
    private WhisperProcessor? processor;
    private readonly Func<string?>? vocabulary;
    private bool missingLogged;
    private string? appliedPrompt;

    /// <param name="vocabulary">
    /// The current vocabulary hint (a short list of terms) or null. Whisper uses it as an initial prompt, so names and
    /// acronyms come out spelled right. Read at each utterance: a change applies from the next one.
    /// </param>
    public WhisperTranscriber(string modelPath, ILogger<WhisperTranscriber> logger, Func<string?>? vocabulary = null)
    {
        this.modelPath = modelPath;
        this.logger = logger;
        this.vocabulary = vocabulary;
        TryLoad();
    }

    private WhisperProcessor BuildProcessor(string? prompt)
    {
        var builder = factory!.CreateBuilder().WithLanguage("pt");
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            builder = builder.WithPrompt(prompt);
        }

        return builder.Build();
    }

    private string? CurrentPrompt()
    {
        try
        {
            return vocabulary?.Invoke();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The vocabulary hint could not be read; transcribing without it.");
            return null;
        }
    }

    /// <summary>True when the model is loaded. A model file that appears after startup (for example a download) is loaded on demand.</summary>
    public bool IsAvailable
    {
        get
        {
            if (processor is null)
            {
                TryLoad();
            }

            return processor is not null;
        }
    }

    private void TryLoad()
    {
        lock (loadLock)
        {
            if (processor is not null)
            {
                return;
            }

            if (!File.Exists(modelPath))
            {
                if (!missingLogged)
                {
                    logger.LogError("Whisper model not found at {ModelPath}.", modelPath);
                    missingLogged = true;
                }

                return;
            }

            try
            {
                factory = WhisperFactory.FromPath(modelPath);
                appliedPrompt = CurrentPrompt();
                processor = BuildProcessor(appliedPrompt);
                missingLogged = false;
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
    }

    public async Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
        {
            return string.Empty;
        }

        var samples = new float[pcm16kMono.Length];
        var span = pcm16kMono.Span;
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = span[i] / 32768f;
        }

        var prompt = CurrentPrompt();
        await processorLock.WaitAsync(cancellationToken);
        try
        {
            ApplyPrompt(prompt);
            var text = new StringBuilder();
            await foreach (var segment in processor!.ProcessAsync(samples, cancellationToken))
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

    /// <summary>Rebuilds the processor (the model stays loaded) when the vocabulary hint changed. Call under the processor lock.</summary>
    private void ApplyPrompt(string? prompt)
    {
        if (prompt == appliedPrompt || processor is null || factory is null)
        {
            return;
        }

        try
        {
            var rebuilt = BuildProcessor(prompt);
            processor.Dispose();
            processor = rebuilt;
            logger.LogInformation("Whisper vocabulary hint changed ({Length} characters).", prompt?.Length ?? 0);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The Whisper vocabulary hint could not be applied; keeping the previous one.");
        }

        appliedPrompt = prompt;
    }

    public void Dispose()
    {
        processor?.Dispose();
        factory?.Dispose();
        processorLock.Dispose();
    }
}
