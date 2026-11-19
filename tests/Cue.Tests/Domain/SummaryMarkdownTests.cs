using Cue.Domain;

namespace Cue.Tests.Domain;

public class SummaryMarkdownTests
{
    private static readonly SummarySections Sections =
        new("ctx", "dec", "acoes", "duvidas", "termos");

    [Fact]
    public void SectionsInOrder()
    {
        var markdown = SummaryMarkdown.Compose(Sections, []);

        var headings = new[]
        {
            "## Contexto", "## Decisões", "## Ações", "## Dúvidas em aberto", "## Termos explicados",
        };
        var positions = headings.Select(h => markdown.IndexOf(h, StringComparison.Ordinal)).ToArray();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.OrderBy(p => p), positions);
        Assert.Contains("ctx", markdown);
        Assert.Contains("termos", markdown);
    }

    [Fact]
    public void AppendsSuggestedQuestions()
    {
        var markdown = SummaryMarkdown.Compose(Sections, ["Primeira?", "Segunda?"]);

        var questionsHeading = markdown.IndexOf("## Perguntas sugeridas", StringComparison.Ordinal);
        Assert.True(questionsHeading > markdown.IndexOf("## Termos explicados", StringComparison.Ordinal));
        Assert.True(markdown.IndexOf("Primeira?", StringComparison.Ordinal) > questionsHeading);
        Assert.True(markdown.IndexOf("Segunda?", StringComparison.Ordinal) > markdown.IndexOf("Primeira?", StringComparison.Ordinal));
        Assert.EndsWith("- Segunda?", markdown);
    }

    [Fact]
    public void FallbackHasOfflineNoticeAndOnlyTheTranscript()
    {
        var meetingId = Guid.NewGuid();
        var segments = new[]
        {
            new TranscriptSegment(meetingId, AudioSource.Me, TimeSpan.FromSeconds(5), "bom dia"),
            new TranscriptSegment(meetingId, AudioSource.System, TimeSpan.FromSeconds(65), "vamos começar"),
        };

        var markdown = SummaryMarkdown.ComposeFallback(segments);

        Assert.Contains("Resumo indisponível: LLM offline", markdown);
        Assert.Contains("[00:00:05 Me] bom dia", markdown);
        Assert.Contains("[00:01:05 System] vamos começar", markdown);
        Assert.DoesNotContain("## Contexto", markdown);
    }
}
