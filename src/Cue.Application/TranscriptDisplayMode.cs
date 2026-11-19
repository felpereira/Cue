namespace Cue.Application;

public enum TranscriptDisplayMode
{
    /// <summary>The original text at once, and the improved text right below it when it is ready.</summary>
    Both,

    /// <summary>Only the improved text; a line appears when its improvement is done.</summary>
    ImprovedOnly,
}

/// <summary>The live window settings, as one object the container can hand out.</summary>
public sealed record LiveWindowOptions(TranscriptDisplayMode Display);

public static class TranscriptDisplay
{
    /// <summary>Reads the setting. An empty value is Both; an unknown one is Both and is reported.</summary>
    public static TranscriptDisplayMode Parse(string? value, out bool isInvalid)
    {
        isInvalid = false;
        if (string.IsNullOrWhiteSpace(value))
        {
            return TranscriptDisplayMode.Both;
        }

        if (Enum.TryParse<TranscriptDisplayMode>(value.Trim(), ignoreCase: true, out var mode) && Enum.IsDefined(mode))
        {
            return mode;
        }

        isInvalid = true;
        return TranscriptDisplayMode.Both;
    }
}
