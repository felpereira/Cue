using System.Text;
using Cue.Domain;

namespace Cue.Application;

public enum ViewLineKind
{
    Speech,
    Question,
    Answer,
}

public sealed record ViewLine(ViewLineKind Kind, TimeSpan Offset, string Text);

/// <summary>Merges the stored snapshot and the live events of one session into ordered, duplicate-free lines.</summary>
public sealed class LiveTranscriptView
{
    private readonly DateTimeOffset meetingStartedAt;
    private readonly List<ViewLine> lines = new();
    private readonly TranscriptDisplayMode mode;
    private readonly Dictionary<(AudioSource, long), SpeechEntry> speech = new();
    private readonly HashSet<(string, DateTimeOffset)> questionKeys = new();
    private readonly HashSet<(long, string)> answerKeys = new();
    private readonly Func<bool>? showRaw;

    /// <param name="showRaw">
    /// True while nothing is being improved (question mode), so ImprovedOnly shows the raw text instead of nothing.
    /// </param>
    public LiveTranscriptView(
        DateTimeOffset meetingStartedAt, TranscriptDisplayMode mode = TranscriptDisplayMode.Both, Func<bool>? showRaw = null)
    {
        this.meetingStartedAt = meetingStartedAt;
        this.mode = mode;
        this.showRaw = showRaw;
    }

    public IReadOnlyList<ViewLine> Lines => lines;

    /// <summary>How many utterances this view knows, shown or hidden.</summary>
    public int SpeechCount => speech.Count;

    /// <summary>How many of them the LLM already improved.</summary>
    public int ImprovedCount => speech.Values.Count(entry => entry.Improved);

    /// <summary>Adds the stored segments, questions and answers to the lines already received.</summary>
    public void Load(
        IReadOnlyList<TranscriptSegment> segments,
        IReadOnlyList<SuggestedQuestion> questions,
        IReadOnlyList<QuestionAnswer>? answers = null)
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

        foreach (var answer in answers ?? [])
        {
            Add(answer);
        }
    }

    /// <summary>Returns the index the line was inserted at, or -1 when it was already present.</summary>
    public int Add(QuestionAnswer answer)
    {
        if (!answerKeys.Add(((long)answer.Offset.TotalMilliseconds, answer.Text)))
        {
            return -1;
        }

        return Insert(new ViewLine(ViewLineKind.Answer, answer.Offset, $"» Resposta sugerida: {Flatten(answer.Text)}"));
    }

    /// <summary>
    /// Returns the index the line was inserted at, or -1 when it was already present or is hidden
    /// (a raw segment in <see cref="TranscriptDisplayMode.ImprovedOnly"/> shows up when it is improved).
    /// </summary>
    public int Add(TranscriptSegment segment)
    {
        var key = KeyOf(segment);
        if (speech.ContainsKey(key))
        {
            return -1;
        }

        var entry = new SpeechEntry(segment.IsImproved ? null : segment.Text, segment.IsImproved);
        speech[key] = entry;
        var line = SpeechLine(segment, entry);
        if (line is null)
        {
            return -1;
        }

        entry.Line = line;
        return Insert(line);
    }

    /// <summary>
    /// Shows the improved text of a segment seen before as raw: with the original above it in Both mode,
    /// or as a line that appears now in ImprovedOnly mode. Returns false when there is nothing to change.
    /// </summary>
    public bool Upgrade(TranscriptSegment improved)
    {
        if (!improved.IsImproved || !speech.TryGetValue(KeyOf(improved), out var entry) || entry.Improved)
        {
            return false;
        }

        entry.Improved = true;
        var line = SpeechLine(improved, entry)!;
        if (entry.Line is null)
        {
            entry.Line = line;
            Insert(line);
            return true;
        }

        var index = lines.FindIndex(existing => ReferenceEquals(existing, entry.Line));
        if (index < 0)
        {
            return false;
        }

        lines[index] = line;
        entry.Line = line;
        return true;
    }

    // Stored offsets are whole milliseconds, so the live copy and the stored copy must share a key.
    private static (AudioSource, long) KeyOf(TranscriptSegment segment) =>
        (segment.Source, (long)segment.StartOffset.TotalMilliseconds);

    /// <summary>The text of a speech line, or null when this mode hides it.</summary>
    private ViewLine? SpeechLine(TranscriptSegment segment, SpeechEntry entry)
    {
        var header = $"[{segment.Source} {segment.StartOffset.ToString(@"hh\:mm\:ss")}]";
        if (!segment.IsImproved)
        {
            return mode == TranscriptDisplayMode.Both || showRaw?.Invoke() == true
                ? new ViewLine(ViewLineKind.Speech, segment.StartOffset, $"{header} {Flatten(segment.Text)}")
                : null;
        }

        var showOriginal = mode == TranscriptDisplayMode.Both && entry.RawText is not null;
        var text = showOriginal
            ? $"{header} {Flatten(entry.RawText!)}\n   ↳ {Flatten(segment.Text)}"
            : $"{header} {Flatten(segment.Text)}";
        return new ViewLine(ViewLineKind.Speech, segment.StartOffset, text);
    }

    private sealed class SpeechEntry
    {
        public SpeechEntry(string? rawText, bool improved)
        {
            RawText = rawText;
            Improved = improved;
        }

        /// <summary>The original text, known only when this view saw the segment before it was improved.</summary>
        public string? RawText { get; }

        public bool Improved { get; set; }

        public ViewLine? Line { get; set; }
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

        if (status.State == CaptureState.NotReady)
        {
            return $"Captura não iniciada: {status.Warning}";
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
