using Cue.Application;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class SummaryServiceTests
{
    private const string SectionsJson =
        "{\"contexto\":\"CTX-TEXT\",\"decisoes\":\"DEC-TEXT\",\"acoes\":\"ACT-TEXT\"," +
        "\"duvidas_em_aberto\":\"DUV-TEXT\",\"termos_explicados\":\"TER-TEXT\"}";

    private sealed class Rig
    {
        public Meeting Meeting { get; } = new(Guid.NewGuid());
        public InMemoryRepository Repository { get; } = new();
        public FakeFileWriter Writer { get; } = new();
        public FakeNotifier Notifier { get; } = new();
        public ListLogger<SummaryService> Logger { get; } = new();

        public Rig()
        {
            Meeting.Start(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero));
            Repository.Segments.Add(new TranscriptSegment(Meeting.Id, AudioSource.Me, TimeSpan.FromSeconds(5), "bom dia"));
            Repository.Segments.Add(new TranscriptSegment(Meeting.Id, AudioSource.System, TimeSpan.FromSeconds(9), "vamos começar"));
        }

        public SummaryService CreateService(Cue.Application.Ports.ILlmClient llm, Cue.Application.Ports.IPromptProvider? prompts = null) =>
            new(llm, Repository, Writer, Notifier, new FakeClock(), Logger, prompts);
    }

    [Fact]
    public async Task ComposesFiveSectionsFromLlm()
    {
        var rig = new Rig();

        await rig.CreateService(new FakeLlm((_, _) => SectionsJson)).GenerateAsync(rig.Meeting, CancellationToken.None);

        var markdown = Assert.Single(rig.Writer.Files).Markdown;
        var order = new[]
        {
            "## Contexto", "CTX-TEXT", "## Decisões", "DEC-TEXT", "## Ações", "ACT-TEXT",
            "## Dúvidas em aberto", "DUV-TEXT", "## Termos explicados", "TER-TEXT",
        };
        var last = -1;
        foreach (var item in order)
        {
            var position = markdown.IndexOf(item, StringComparison.Ordinal);
            Assert.True(position > last, $"'{item}' missing or out of order");
            last = position;
        }
    }

    [Fact]
    public async Task AppendsQuestionsSection()
    {
        var rig = new Rig();
        rig.Repository.Questions.Add(new SuggestedQuestion(rig.Meeting.Id, "Segunda?", new DateTimeOffset(2026, 11, 19, 10, 14, 0, TimeSpan.Zero)));
        rig.Repository.Questions.Add(new SuggestedQuestion(rig.Meeting.Id, "Primeira?", new DateTimeOffset(2026, 11, 19, 10, 7, 0, TimeSpan.Zero)));

        await rig.CreateService(new FakeLlm((_, _) => SectionsJson)).GenerateAsync(rig.Meeting, CancellationToken.None);

        var markdown = rig.Writer.Files[0].Markdown;
        var heading = markdown.IndexOf("## Perguntas sugeridas", StringComparison.Ordinal);
        Assert.True(heading > markdown.IndexOf("TER-TEXT", StringComparison.Ordinal));
        Assert.True(markdown.IndexOf("- Primeira?", StringComparison.Ordinal) > heading);
        Assert.True(markdown.IndexOf("- Segunda?", StringComparison.Ordinal) > markdown.IndexOf("- Primeira?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WritesFileAndPersists()
    {
        var rig = new Rig();

        await rig.CreateService(new FakeLlm((_, _) => SectionsJson)).GenerateAsync(rig.Meeting, CancellationToken.None);

        var file = Assert.Single(rig.Writer.Files);
        Assert.Equal(rig.Meeting.StartedAt, file.StartedAt);
        var saved = Assert.Single(rig.Repository.Summaries);
        Assert.Equal(rig.Meeting.Id, saved.MeetingId);
        Assert.Equal(file.Markdown, saved.Summary.Markdown);
        Assert.False(saved.Summary.IsFallback);
        Assert.Equal(@"C:\Cue\resumo.md", saved.FilePath);
    }

    [Fact]
    public async Task NotifiesFilePath()
    {
        var rig = new Rig();

        await rig.CreateService(new FakeLlm((_, _) => SectionsJson)).GenerateAsync(rig.Meeting, CancellationToken.None);

        Assert.Contains(rig.Notifier.Notifications, n => n.Message == @"C:\Cue\resumo.md");
    }

    [Fact]
    public async Task LlmOfflineWritesTranscriptFallback()
    {
        var rig = new Rig();

        await rig.CreateService(FakeLlm.Offline()).GenerateAsync(rig.Meeting, CancellationToken.None);

        var markdown = Assert.Single(rig.Writer.Files).Markdown;
        Assert.Contains("Resumo indisponível: LLM offline", markdown);
        Assert.Contains("[00:00:05 Me] bom dia", markdown);
        Assert.Contains("[00:00:09 System] vamos começar", markdown);
        Assert.DoesNotContain("## Contexto", markdown);
        Assert.True(Assert.Single(rig.Repository.Summaries).Summary.IsFallback);
        Assert.Contains(rig.Logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task WriteFailureIsLoggedAndSwallowed()
    {
        var rig = new Rig();
        rig.Writer.Throw = true;
        rig.Repository.ThrowOnSaveSummary = true;

        await rig.CreateService(new FakeLlm((_, _) => SectionsJson)).GenerateAsync(rig.Meeting, CancellationToken.None);

        Assert.Equal(2, rig.Logger.Entries.Count(e => e.Level == LogLevel.Error));
        Assert.Empty(rig.Notifier.Notifications);
    }

    [Fact]
    public async Task UsesTheSummaryAndPartialNotesPromptsFromTheProvider()
    {
        var rig = new Rig();
        rig.Repository.Segments.Clear();
        for (var i = 0; i < 12; i++)
        {
            rig.Repository.Segments.Add(new TranscriptSegment(
                rig.Meeting.Id, AudioSource.System, TimeSpan.FromSeconds(i * 10), new string('x', 1000) + i));
        }

        var llm = new FakeLlm((system, _) => system == "PROMPT-NOTAS" ? "nota" : SectionsJson);
        var prompts = new FakePromptProvider(kind => kind switch
        {
            Cue.Application.Ports.PromptKind.Summary => "PROMPT-RESUMO",
            Cue.Application.Ports.PromptKind.PartialNotes => "PROMPT-NOTAS",
            _ => "outro",
        });

        await rig.CreateService(llm, prompts).GenerateAsync(rig.Meeting, CancellationToken.None);

        Assert.All(llm.Requests.SkipLast(1), request => Assert.Equal("PROMPT-NOTAS", request.System));
        Assert.True(llm.Requests.Count >= 3);
        Assert.Equal("PROMPT-RESUMO", llm.Requests[^1].System);
    }

    [Fact]
    public async Task ChunksLongTranscriptIntoPartialNotesBeforeTheFinalSummary()
    {
        var rig = new Rig();
        rig.Repository.Segments.Clear();
        for (var i = 0; i < 12; i++)
        {
            rig.Repository.Segments.Add(new TranscriptSegment(
                rig.Meeting.Id, AudioSource.System, TimeSpan.FromSeconds(i * 10), new string('x', 1000) + i));
        }

        var partialCount = 0;
        var llm = new FakeLlm((system, _) => system.StartsWith("Extraia notas", StringComparison.Ordinal)
            ? $"nota-{++partialCount}"
            : SectionsJson);

        await rig.CreateService(llm).GenerateAsync(rig.Meeting, CancellationToken.None);

        Assert.True(partialCount >= 2);
        var final = llm.Requests[^1];
        Assert.DoesNotContain("Extraia notas", final.System);
        Assert.Contains("nota-1", final.User);
        Assert.Contains($"nota-{partialCount}", final.User);
        Assert.Equal(partialCount + 1, llm.Requests.Count);
    }
}
