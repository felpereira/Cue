using System.Text;
using System.Text.Json;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>One suggestion pass: new segments to the LLM, up to 3 new questions persisted and shown.</summary>
public sealed class SuggestionCycle
{
    private const int MaxQuestions = 3;

    private readonly ILlmClient llm;
    private readonly IMeetingRepository repository;
    private readonly INotifier notifier;
    private readonly IClock clock;
    private readonly ILogger<SuggestionCycle> logger;
    private readonly TimeSpan timeout;
    private readonly SessionFeed? feed;
    private readonly IPromptProvider? prompts;
    private readonly IImprovementFlush? flush;
    private readonly TimeSpan flushTimeout;

    private readonly HashSet<(AudioSource, TimeSpan)> analyzed = new();
    private readonly HashSet<string> shown = new();
    private Guid currentMeetingId;

    public SuggestionCycle(
        ILlmClient llm,
        IMeetingRepository repository,
        INotifier notifier,
        IClock clock,
        ILogger<SuggestionCycle> logger,
        TimeSpan? timeout = null,
        SessionFeed? feed = null,
        IPromptProvider? prompts = null,
        IImprovementFlush? flush = null,
        TimeSpan? flushTimeout = null)
    {
        this.feed = feed;
        this.prompts = prompts;
        this.flush = flush;
        this.flushTimeout = flushTimeout ?? TimeSpan.FromSeconds(60);
        this.llm = llm;
        this.repository = repository;
        this.notifier = notifier;
        this.clock = clock;
        this.logger = logger;
        this.timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task RunAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        await WaitForPendingImprovementAsync(meetingId, cancellationToken);

        if (meetingId != currentMeetingId)
        {
            currentMeetingId = meetingId;
            analyzed.Clear();
            shown.Clear();
        }

        var segments = await repository.ListSegmentsAsync(meetingId, cancellationToken);
        // Only segments the LLM improved are used; a raw Whisper text is never sent for suggestions.
        var fresh = segments.Where(s => s.IsImproved && !analyzed.Contains((s.Source, s.StartOffset))).ToList();
        if (fresh.Count == 0)
        {
            return;
        }

        var raw = await TryAskLlmAsync(fresh, cancellationToken);
        if (raw is null)
        {
            return;
        }

        foreach (var segment in fresh)
        {
            analyzed.Add((segment.Source, segment.StartOffset));
        }

        var questions = TryParseQuestions(raw);
        if (questions is null)
        {
            return;
        }

        await ShowNewQuestionsAsync(meetingId, questions, cancellationToken);
    }

    /// <summary>Lets the last utterance finish its improvement, so the questions see every sentence up to now.</summary>
    private async Task WaitForPendingImprovementAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        if (flush is null)
        {
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(flushTimeout);
        try
        {
            await flush.FlushAsync(meetingId, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Waiting for the pending improvement timed out; only the segments already improved are used.");
        }
    }

    private async Task<string?> TryAskLlmAsync(List<TranscriptSegment> fresh, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            return await llm.CompleteAsync(CurrentPrompt(), BuildTranscript(fresh), timeoutSource.Token);
        }
        catch (Exception exception) when (exception is LlmUnavailableException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "LLM unavailable; suggestion cycle skipped.");
            return null;
        }
    }

    private string CurrentPrompt() => prompts?.Get(PromptKind.Questions) ?? PromptDefaults.For(PromptKind.Questions);

    private static string BuildTranscript(IEnumerable<TranscriptSegment> segments)
    {
        var builder = new StringBuilder();
        foreach (var segment in segments.OrderBy(s => s.StartOffset))
        {
            builder.AppendLine($"[{segment.Source} {segment.StartOffset.ToString(@"hh\:mm\:ss")}] {segment.Text}");
        }

        return builder.ToString();
    }

    private List<string>? TryParseQuestions(string raw)
    {
        try
        {
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            if (start < 0 || end <= start)
            {
                throw new JsonException("No JSON object in the LLM answer.");
            }

            using var document = JsonDocument.Parse(JsonObjectExtractor.First(raw[start..(end + 1)]));
            return document.RootElement.GetProperty("perguntas")
                .EnumerateArray()
                .Select(item => item.GetString() ?? string.Empty)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Select(text => text.Trim())
                .ToList();
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning(exception, "LLM answer was not valid question JSON; cycle skipped.");
            return null;
        }
    }

    private async Task ShowNewQuestionsAsync(Guid meetingId, List<string> questions, CancellationToken cancellationToken)
    {
        var accepted = new List<string>();
        foreach (var question in questions)
        {
            if (accepted.Count == MaxQuestions)
            {
                break;
            }

            var key = QuestionNormalizer.Normalize(question);
            if (key.Length > 0 && shown.Add(key))
            {
                accepted.Add(question);
            }
        }

        if (accepted.Count == 0)
        {
            return;
        }

        foreach (var question in accepted)
        {
            var suggested = new SuggestedQuestion(meetingId, question, clock.UtcNow);
            await repository.AppendQuestionAsync(suggested, cancellationToken);
            feed?.PublishQuestion(suggested);
        }

        notifier.NotifyQuestions(accepted);
    }
}
