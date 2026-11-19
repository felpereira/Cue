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

    private const string SystemPrompt =
        "Você acompanha uma reunião em andamento. Leia o trecho da transcrição e sugira até 3 perguntas " +
        "pertinentes que o participante poderia fazer agora, apenas nestas categorias: " +
        "jargão não explicado, premissa oculta e decisão sem responsável. " +
        "Escreva as perguntas em português do Brasil, curtas e diretas. " +
        "Responda somente com JSON no formato {\"perguntas\":[\"...\"]}. " +
        "Se nada for pertinente, responda {\"perguntas\":[]}.";

    private readonly ILlmClient llm;
    private readonly IMeetingRepository repository;
    private readonly INotifier notifier;
    private readonly IClock clock;
    private readonly ILogger<SuggestionCycle> logger;
    private readonly TimeSpan timeout;
    private readonly SessionFeed? feed;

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
        SessionFeed? feed = null)
    {
        this.feed = feed;
        this.llm = llm;
        this.repository = repository;
        this.notifier = notifier;
        this.clock = clock;
        this.logger = logger;
        this.timeout = timeout ?? TimeSpan.FromSeconds(30);
    }

    public async Task RunAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        if (meetingId != currentMeetingId)
        {
            currentMeetingId = meetingId;
            analyzed.Clear();
            shown.Clear();
        }

        var segments = await repository.ListSegmentsAsync(meetingId, cancellationToken);
        var fresh = segments.Where(s => !analyzed.Contains((s.Source, s.StartOffset))).ToList();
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

    private async Task<string?> TryAskLlmAsync(List<TranscriptSegment> fresh, CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            return await llm.CompleteAsync(SystemPrompt, BuildTranscript(fresh), timeoutSource.Token);
        }
        catch (Exception exception) when (exception is LlmUnavailableException or OperationCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "LLM unavailable; suggestion cycle skipped.");
            return null;
        }
    }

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

            using var document = JsonDocument.Parse(raw[start..(end + 1)]);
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
