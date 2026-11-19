using System.Text;

namespace Cue.Domain;

public sealed record SummarySections(
    string Context,
    string Decisions,
    string Actions,
    string OpenQuestions,
    string ExplainedTerms);

public static class SummaryMarkdown
{
    public const string OfflineNotice = "Resumo indisponível: LLM offline";

    public static string Compose(SummarySections sections, IReadOnlyList<string> suggestedQuestions)
    {
        var builder = new StringBuilder();
        AppendSection(builder, "Contexto", sections.Context);
        AppendSection(builder, "Decisões", sections.Decisions);
        AppendSection(builder, "Ações", sections.Actions);
        AppendSection(builder, "Dúvidas em aberto", sections.OpenQuestions);
        AppendSection(builder, "Termos explicados", sections.ExplainedTerms);
        AppendSection(builder, "Perguntas sugeridas", string.Join(Environment.NewLine, suggestedQuestions.Select(q => $"- {q}")));
        return builder.ToString().TrimEnd();
    }

    public static string ComposeFallback(IReadOnlyList<TranscriptSegment> segments)
    {
        var lines = segments.Select(s => $"[{s.StartOffset.ToString(@"hh\:mm\:ss")} {s.Source}] {s.Text}");
        var builder = new StringBuilder();
        builder.AppendLine($"> {OfflineNotice}");
        builder.AppendLine();
        AppendSection(builder, "Transcrição", string.Join(Environment.NewLine, lines));
        return builder.ToString().TrimEnd();
    }

    private static void AppendSection(StringBuilder builder, string title, string body)
    {
        builder.AppendLine($"## {title}");
        builder.AppendLine();
        builder.AppendLine(body.Trim());
        builder.AppendLine();
    }
}
