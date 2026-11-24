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

    /// <param name="transcript">All segments of the meeting. When given, the full transcript is appended at the end, with the improved text only.</param>
    public static string Compose(SummarySections sections, IReadOnlyList<string> suggestedQuestions, IReadOnlyList<TranscriptSegment>? transcript = null)
    {
        var builder = new StringBuilder();
        AppendSection(builder, "Contexto", sections.Context);
        AppendSection(builder, "Decisões", sections.Decisions);
        AppendSection(builder, "Ações", sections.Actions);
        AppendSection(builder, "Dúvidas em aberto", sections.OpenQuestions);
        AppendSection(builder, "Termos explicados", sections.ExplainedTerms);
        AppendSection(builder, "Perguntas sugeridas", string.Join(Environment.NewLine, suggestedQuestions.Select(q => $"- {q}")));
        if (transcript is { Count: > 0 })
        {
            AppendSection(builder, "Transcrição completa (melhorada)", ImprovedTranscript(transcript));
        }

        return builder.ToString().TrimEnd();
    }

    private static string ImprovedTranscript(IReadOnlyList<TranscriptSegment> segments)
    {
        var improved = segments.Where(s => s.IsImproved).OrderBy(s => s.StartOffset).ToList();
        var lines = improved.Select(s => $"[{s.StartOffset.ToString(@"hh\:mm\:ss")} {s.Source}] {s.Text}").ToList();
        var left = segments.Count - improved.Count;
        if (left > 0)
        {
            lines.Add(string.Empty);
            lines.Add($"> {left} fala(s) não puderam ser melhoradas e ficaram fora desta transcrição.");
        }

        return lines.Count == 0 ? "-" : string.Join(Environment.NewLine, lines);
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
