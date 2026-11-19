using System.Text;
using System.Text.Json;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>Builds the Markdown summary at the end of a meeting, writes the file and persists it.</summary>
public sealed class SummaryService : ISummaryGenerator
{
    private const int ChunkCharacterLimit = 6000;

    private const string NotesPrompt =
        "Extraia notas objetivas, em português, deste trecho de reunião: contexto, decisões, ações com responsável, " +
        "dúvidas em aberto e termos técnicos explicados. Responda só com as notas, em tópicos.";

    private const string SummaryPrompt =
        "Você resume reuniões em português do Brasil. Com base no material, responda somente com JSON no formato " +
        "{\"contexto\":\"...\",\"decisoes\":\"...\",\"acoes\":\"...\",\"duvidas_em_aberto\":\"...\",\"termos_explicados\":\"...\"}. " +
        "Cada valor é texto em Markdown (tópicos com '-'). Use \"-\" quando não houver conteúdo.";

    private readonly ILlmClient llm;
    private readonly IMeetingRepository repository;
    private readonly ISummaryFileWriter fileWriter;
    private readonly INotifier notifier;
    private readonly IClock clock;
    private readonly ILogger<SummaryService> logger;

    public SummaryService(
        ILlmClient llm,
        IMeetingRepository repository,
        ISummaryFileWriter fileWriter,
        INotifier notifier,
        IClock clock,
        ILogger<SummaryService> logger)
    {
        this.llm = llm;
        this.repository = repository;
        this.fileWriter = fileWriter;
        this.notifier = notifier;
        this.clock = clock;
        this.logger = logger;
    }

    public async Task GenerateAsync(Meeting meeting, CancellationToken cancellationToken)
    {
        var segments = await repository.ListSegmentsAsync(meeting.Id, cancellationToken);
        var questions = await repository.ListQuestionsAsync(meeting.Id, cancellationToken);

        var (markdown, isFallback) = await ComposeAsync(segments, questions, cancellationToken);
        var startedAt = meeting.StartedAt ?? clock.UtcNow;

        var path = await TryWriteFileAsync(startedAt, markdown, cancellationToken);
        await TrySaveSummaryAsync(meeting.Id, new MeetingSummary(markdown, clock.UtcNow, isFallback), path, cancellationToken);

        if (path is not null)
        {
            notifier.Notify("Resumo da reunião", path);
        }
    }

    private async Task<(string Markdown, bool IsFallback)> ComposeAsync(
        IReadOnlyList<TranscriptSegment> segments,
        IReadOnlyList<SuggestedQuestion> questions,
        CancellationToken cancellationToken)
    {
        try
        {
            var material = await BuildMaterialAsync(segments, cancellationToken);
            var raw = await llm.CompleteAsync(SummaryPrompt, material, cancellationToken);
            var sections = ParseSections(raw);
            var texts = questions.OrderBy(q => q.ShownAt).Select(q => q.Text).ToList();
            return (SummaryMarkdown.Compose(sections, texts), false);
        }
        catch (LlmUnavailableException exception)
        {
            logger.LogWarning(exception, "LLM unavailable; writing transcript-only summary.");
            return (SummaryMarkdown.ComposeFallback(segments), true);
        }
    }

    private async Task<string> BuildMaterialAsync(IReadOnlyList<TranscriptSegment> segments, CancellationToken cancellationToken)
    {
        var lines = segments
            .OrderBy(s => s.StartOffset)
            .Select(s => $"[{s.Source} {s.StartOffset.ToString(@"hh\:mm\:ss")}] {s.Text}")
            .ToList();
        var chunks = SplitIntoChunks(lines);
        if (chunks.Count == 1)
        {
            return chunks[0];
        }

        var notes = new StringBuilder();
        for (var i = 0; i < chunks.Count; i++)
        {
            var partial = await llm.CompleteAsync(NotesPrompt, chunks[i], cancellationToken);
            notes.AppendLine($"Notas da parte {i + 1}:");
            notes.AppendLine(partial.Trim());
            notes.AppendLine();
        }

        return notes.ToString();
    }

    private static List<string> SplitIntoChunks(List<string> lines)
    {
        var chunks = new List<string>();
        var current = new StringBuilder();
        foreach (var line in lines)
        {
            if (current.Length > 0 && current.Length + line.Length > ChunkCharacterLimit)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            current.AppendLine(line);
        }

        chunks.Add(current.ToString());
        return chunks;
    }

    private SummarySections ParseSections(string raw)
    {
        try
        {
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            using var document = JsonDocument.Parse(raw[start..(end + 1)]);
            var root = document.RootElement;
            return new SummarySections(
                Read(root, "contexto"),
                Read(root, "decisoes"),
                Read(root, "acoes"),
                Read(root, "duvidas_em_aberto"),
                Read(root, "termos_explicados"));
        }
        catch (Exception exception) when (exception is JsonException or ArgumentOutOfRangeException or InvalidOperationException)
        {
            logger.LogWarning(exception, "LLM summary was not valid JSON; using the raw text as context.");
            return new SummarySections(raw.Trim(), "-", "-", "-", "-");
        }
    }

    private static string Read(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "-"
            : "-";

    private async Task<string?> TryWriteFileAsync(DateTimeOffset startedAt, string markdown, CancellationToken cancellationToken)
    {
        try
        {
            return await fileWriter.WriteAsync(startedAt, markdown, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Failed to write the summary file.");
            return null;
        }
    }

    private async Task TrySaveSummaryAsync(Guid meetingId, MeetingSummary summary, string? path, CancellationToken cancellationToken)
    {
        try
        {
            await repository.SaveSummaryAsync(meetingId, summary, path, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Failed to persist the summary.");
        }
    }
}
