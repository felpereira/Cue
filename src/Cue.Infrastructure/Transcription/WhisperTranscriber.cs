using System.Text;
using Cue.Application.Ports;
using Microsoft.Extensions.Logging;
using Whisper.net;

namespace Cue.Infrastructure.Transcription;

/// <summary>Speed settings for live questions.</summary>
/// <param name="Threads">Processor threads used by one transcription.</param>
/// <param name="FitAudioContext">
/// Whisper normally processes a 30 s window whatever the length. Sizing it to the audio is several times faster.
/// </param>
public sealed record WhisperTuning(int Threads, bool FitAudioContext);

/// <summary>Local Whisper transcription in Brazilian Portuguese. Missing model or runtime means unavailable, never a crash.</summary>
public sealed class WhisperTranscriber : ITranscriber, IDisposable
{
    private const int FullAudioContext = 1500; // 30 s at 50 frames per second
    private const int AudioContextMargin = 256;
    private const int SamplesPerContextFrame = 320;

    /// <summary>The tail of the earlier speech that goes in the prompt: Whisper reads about 220 tokens, the vocabulary already takes most.</summary>
    private const int MaxPreviousCharacters = 120;

    private readonly WhisperTuning? tuning;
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
    public WhisperTranscriber(
        string modelPath, ILogger<WhisperTranscriber> logger, Func<string?>? vocabulary = null, WhisperTuning? tuning = null)
    {
        this.tuning = tuning;
        this.modelPath = modelPath;
        this.logger = logger;
        this.vocabulary = vocabulary;
        TryLoad();
    }

    private WhisperProcessor BuildProcessor(string? prompt, int? audioContext = null)
    {
        var builder = factory!.CreateBuilder().WithLanguage("pt");
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            builder = builder.WithPrompt(prompt);
        }

        if (tuning is not null)
        {
            builder = builder.WithThreads(tuning.Threads).WithNoContext();
        }

        if (audioContext is { } size)
        {
            builder = builder.WithAudioContextSize(size);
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

    public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
        TranscribeAsync(pcm16kMono, null, cancellationToken);

    public async Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, string? previousText, CancellationToken cancellationToken)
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
            if (tuning is { FitAudioContext: true })
            {
                // The context size is fixed when a processor is built, and building one costs next to nothing.
                var size = Math.Min(FullAudioContext, samples.Length / SamplesPerContextFrame + AudioContextMargin);

                // A short piece alone has little to go on: the words before it, from the same question, say what it is about.
                await using var sized = BuildProcessor(WithPrevious(prompt, previousText), size);
                return await ReadAsync(sized, samples, cancellationToken);
            }

            ApplyPrompt(prompt);
            return await ReadAsync(processor!, samples, cancellationToken);
        }
        finally
        {
            processorLock.Release();
        }
    }

    /// <summary>The vocabulary, then the end of what was said before, which is what Whisper treats as the text it continues.</summary>
    private static string? WithPrevious(string? vocabulary, string? previousText)
    {
        if (string.IsNullOrWhiteSpace(previousText))
        {
            return vocabulary;
        }

        var tail = previousText.Trim();
        if (tail.Length > MaxPreviousCharacters)
        {
            // From a word start, so the prompt does not begin in the middle of a word.
            var space = tail.IndexOf(' ', tail.Length - MaxPreviousCharacters);
            tail = space < 0 ? tail[^MaxPreviousCharacters..] : tail[(space + 1)..];
        }

        return string.IsNullOrWhiteSpace(vocabulary) ? tail : vocabulary.TrimEnd('.', ' ') + ". " + tail;
    }

    private static async Task<string> ReadAsync(WhisperProcessor source, float[] samples, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        await foreach (var segment in source.ProcessAsync(samples, cancellationToken))
        {
            text.Append(segment.Text);
        }

        return text.ToString().Trim();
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
