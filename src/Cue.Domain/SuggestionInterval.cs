namespace Cue.Domain;

public sealed record SuggestionInterval
{
    private const int MinimumMinutes = 5;
    private const int MaximumMinutes = 10;
    private const int DefaultMinutes = 7;

    private SuggestionInterval(TimeSpan value, bool wasCorrected)
    {
        Value = value;
        WasCorrected = wasCorrected;
    }

    public TimeSpan Value { get; }
    public bool WasCorrected { get; }

    public static SuggestionInterval FromMinutes(int minutes)
    {
        var isValid = minutes is >= MinimumMinutes and <= MaximumMinutes;
        return isValid
            ? new SuggestionInterval(TimeSpan.FromMinutes(minutes), wasCorrected: false)
            : new SuggestionInterval(TimeSpan.FromMinutes(DefaultMinutes), wasCorrected: true);
    }
}
