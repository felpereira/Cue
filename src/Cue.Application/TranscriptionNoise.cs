using System.Text.RegularExpressions;

namespace Cue.Application;

/// <summary>Recognises what Whisper invents from silence or room noise, so it never reaches the transcript.</summary>
public static partial class TranscriptionNoise
{
    private static readonly HashSet<string> Phrases = new(StringComparer.Ordinal)
    {
        "obrigado", "obrigada", "muito obrigado", "muito obrigada", "e ai", "tchau", "ate a proxima",
        "ate o proximo video", "obrigado por assistir", "obrigado por assistirem", "legendas pela comunidade amara org",
        "inscreva se no canal", "mm hmm", "hum", "tá", "ta",
    };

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
}
