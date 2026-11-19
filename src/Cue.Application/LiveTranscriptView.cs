using System.Text;
using Cue.Domain;

namespace Cue.Application;

public enum ViewLineKind
{
    Speech,
    Question,
}

public sealed record ViewLine(ViewLineKind Kind, TimeSpan Offset, string Text);

/// <summary>Merges the stored snapshot and the live events of one session into ordered, duplicate-free lines.</summary>
public sealed class LiveTranscriptView
{
    private readonly DateTimeOffset meetingStartedAt;
    private readonly List<ViewLine> lines = new();
    private readonly HashSet<(AudioSource, long)> speechKeys = new();
    private readonly HashSet<(string, DateTimeOffset)> questionKeys = new();

    public LiveTranscriptView(DateTimeOffset meetingStartedAt) => this.meetingStartedAt = meetingStartedAt;

    public IReadOnlyList<ViewLine> Lines => lines;

    /// <summary>Adds the stored segments and questions to the lines already received.</summary>
    public void Load(IReadOnlyList<TranscriptSegment> segments, IReadOnlyList<SuggestedQuestion> questions)
    {
        foreach (var segment in segments)
        {
            Add(segment);
        }

        foreach (var question in questions)
        {
            Add(question);
        }
    }

    /// <summary>Returns the index the line was inserted at, or -1 when it was already present.</summary>
    public int Add(TranscriptSegment segment)
    {
        // Stored offsets are whole milliseconds, so the live copy and the stored copy must share a key.
        if (!speechKeys.Add((segment.Source, (long)segment.StartOffset.TotalMilliseconds)))
        {
            return -1;
        }

        var text = $"[{segment.Source} {segment.StartOffset.ToString(@"hh\:mm\:ss")}] {Flatten(segment.Text)}";
        return Insert(new ViewLine(ViewLineKind.Speech, segment.StartOffset, text));
    }

    /// <summary>Returns the index the line was inserted at, or -1 when it was already present.</summary>
    public int Add(SuggestedQuestion question)
    {
        if (!questionKeys.Add((question.Text, question.ShownAt)))
        {
            return -1;
        }

        return Insert(new ViewLine(ViewLineKind.Question, question.ShownAt - meetingStartedAt, $"? {Flatten(question.Text)}"));
    }

    public static string Describe(CaptureStatus status)
    {
        if (status.State == CaptureState.ModelMissing)
        {
            return "Modelo de transcrição ausente";
        }

        if (status.State == CaptureState.Stopped)
        {
            return status.FailedSources.Count == 0
                ? "Captura parada"
                : $"Captura parada | Falha: {JoinSources(status.FailedSources)}";
        }

        var builder = new StringBuilder("Capturando: ");
        builder.Append(status.ActiveSources.Count == 0 ? "nenhuma origem ativa" : JoinSources(status.ActiveSources));
        if (status.FailedSources.Count > 0)
        {
            builder.Append(" | Falha: ").Append(JoinSources(status.FailedSources));
        }

        if (!string.IsNullOrWhiteSpace(status.Warning))
        {
            builder.Append(" | Aviso: ").Append(status.Warning);
        }

        return builder.ToString();
    }

    private int Insert(ViewLine line)
    {
        var index = lines.Count;
        while (index > 0 && lines[index - 1].Offset > line.Offset)
        {
            index--;
        }

        lines.Insert(index, line);
        return index;
    }

    private static string JoinSources(IEnumerable<AudioSource> sources) =>
        string.Join(", ", sources.OrderBy(source => source));

    private static string Flatten(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(char.IsControl(character) || character == (char)0x2028 || character == (char)0x2029 ? ' ' : character);
        }

        return builder.ToString().Trim();
    }
}
