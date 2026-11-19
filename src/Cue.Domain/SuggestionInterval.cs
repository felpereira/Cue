namespace Cue.Domain;

public sealed record SuggestionInterval
{
    private const int MinimumSeconds = 30;
    private const int MaximumSeconds = 600;
    private const int DefaultSeconds = 420;

    private SuggestionInterval(TimeSpan value, bool wasCorrected)
    {
        Value = value;
        WasCorrected = wasCorrected;
    }

    public TimeSpan Value { get; }
    public bool WasCorrected { get; }

    public static SuggestionInterval FromSeconds(int seconds)
    {
        var isValid = seconds is >= MinimumSeconds and <= MaximumSeconds;
        return isValid
            ? new SuggestionInterval(TimeSpan.FromSeconds(seconds), wasCorrected: false)
            : new SuggestionInterval(TimeSpan.FromSeconds(DefaultSeconds), wasCorrected: true);
    }
}
