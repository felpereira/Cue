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
    private readonly Dictionary<(AudioSource, long), (ViewLine Line, bool Improved)> speech = new();
    private readonly HashSet<(string, DateTimeOffset)> questionKeys = new();

    public LiveTranscriptView(DateTimeOffset meetingStartedAt) => this.meetingStartedAt = meetingStartedAt;

    public IReadOnlyList<ViewLine> Lines => lines;

    /// <summary>Adds the stored segments and questions to the lines already received.</summary>
    public void Load(IReadOnlyList<TranscriptSegment> segments, IReadOnlyList<SuggestedQuestion> questions)
    {
        foreach (var segment in segments)
        {
            if (Add(segment) < 0)
            {
                Upgrade(segment);
            }
        }

        foreach (var question in questions)
        {
            Add(question);
        }
    }

    /// <summary>Returns the index the line was inserted at, or -1 when it was already present.</summary>
    public int Add(TranscriptSegment segment)
    {
        var key = KeyOf(segment);
        if (speech.ContainsKey(key))
        {
            return -1;
        }

        var line = SpeechLine(segment);
        speech[key] = (line, segment.IsImproved);
        return Insert(line);
    }

    /// <summary>Replaces a raw line by its improved text. Returns false when there is nothing to change.</summary>
    public bool Upgrade(TranscriptSegment improved)
    {
        var key = KeyOf(improved);
        if (!improved.IsImproved || !speech.TryGetValue(key, out var current) || current.Improved)
        {
            return false;
        }

        var index = lines.FindIndex(line => ReferenceEquals(line, current.Line));
        if (index < 0)
        {
            return false;
        }

        var upgraded = SpeechLine(improved);
        lines[index] = upgraded;
        speech[key] = (upgraded, true);
        return true;
    }

    // Stored offsets are whole milliseconds, so the live copy and the stored copy must share a key.
    private static (AudioSource, long) KeyOf(TranscriptSegment segment) =>
        (segment.Source, (long)segment.StartOffset.TotalMilliseconds);

    private static ViewLine SpeechLine(TranscriptSegment segment) =>
        new(ViewLineKind.Speech, segment.StartOffset, $"[{segment.Source} {segment.StartOffset.ToString(@"hh\:mm\:ss")}] {Flatten(segment.Text)}");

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
