using System.Text.RegularExpressions;

namespace Cue.Application;

/// <summary>
/// Recognises what Whisper invents from silence or room noise, so it never reaches the transcript, and removes what it
/// writes between the words: "[Música]", "(aplausos)", music notes and a word repeated in a loop.
/// </summary>
public static partial class TranscriptionNoise
{
    private static readonly HashSet<string> Phrases = new(StringComparer.Ordinal)
    {
        "obrigado", "obrigada", "muito obrigado", "muito obrigada", "e ai", "tchau", "ate a proxima",
        "ate o proximo video", "obrigado por assistir", "obrigado por assistirem", "legendas pela comunidade amara org",
        "inscreva se no canal", "mm hmm", "hum", "tá", "ta",
    };

    /// <summary>The text without sound annotations and loops; empty when nothing but those was there.</summary>
    public static string StripAnnotations(string text)
    {
        var stripped = Bracketed().Replace(text, " ");
        stripped = Described().Replace(stripped, " ");
        stripped = Notes().Replace(stripped, " ");
        stripped = Loop().Replace(stripped, "${word}");
        stripped = BeforePunctuation().Replace(Spaces().Replace(stripped, " "), "$1").Trim();
        return stripped.Any(char.IsLetterOrDigit) ? stripped : string.Empty;
    }

    public static bool IsNoise(string text)
    {
        var normalized = Normalize(text);
        return normalized.Length == 0
            || Phrases.Contains(normalized)
            || normalized.StartsWith("legendas pela comunidade", StringComparison.Ordinal);
    }

    private static string Normalize(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var plain = new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
            != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        return Separators().Replace(plain.ToLowerInvariant(), " ").Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex Separators();

    // Whisper marks sounds between brackets: [Música], [BLANK_AUDIO], [ Silence ].
    [GeneratedRegex(@"\[[^\]\r\n]{0,40}\]")]
    private static partial Regex Bracketed();

    // ...and sometimes between parentheses. Only the sounds: "(que é bem rápido)" is speech.
    [GeneratedRegex(
        @"\(\s*(m[uú]sica( de fundo| suave| alta| ao fundo)?|aplausos|risos|risadas|sil[eê]ncio|ru[ií]do|som|barulho|palmas|inaud[ií]vel|tosse|suspiro)\s*\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Described();

    [GeneratedRegex("[\u266A\u266B\u266C]+")]
    private static partial Regex Notes();

    // "C, C, C, C": the same word four times or more in a row is the decoder looping, not someone speaking.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?<word>[\p{L}\p{N}]+)(?:[\s,.;:!?-]+\k<word>(?![\p{L}\p{N}])){3,}", RegexOptions.IgnoreCase)]
    private static partial Regex Loop();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+([,.;:!?])")]
    private static partial Regex BeforePunctuation();
}
