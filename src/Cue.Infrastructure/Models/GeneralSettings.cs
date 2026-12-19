using System.Text.Json;
using Cue.Domain;

namespace Cue.Infrastructure.Models;

/// <summary>
/// General options saved by the settings screen and the tray menu: whether questions are generated, the time
/// between them, the chosen meeting context and the chosen resume. Changes apply right away, with no restart.
/// </summary>
public sealed class GeneralSettings
{
    private readonly string path;
    private readonly object gate = new();
    private bool questionsEnabled = true;
    private int? intervalSeconds;
    private string? contextId;
    private string? profileId;

    /// <param name="path">The JSON file. A missing or unreadable file means the defaults.</param>
    public GeneralSettings(string path)
    {
        this.path = path;
        Load();
    }

    /// <summary>False means record and transcribe only, with no question generation.</summary>
    public bool QuestionsEnabled
    {
        get { lock (gate) { return questionsEnabled; } }
    }

    /// <summary>The saved time between questions in seconds, or null to use the appsettings.json value.</summary>
    public int? IntervalSeconds
    {
        get { lock (gate) { return intervalSeconds; } }
    }

    /// <summary>The chosen meeting context (its file name without extension), or null for none.</summary>
    public string? ContextId
    {
        get { lock (gate) { return contextId; } }
    }

    /// <summary>
    /// The file whose resume and ready answers are used in question mode, apart from the meeting context; null means the
    /// ones of the chosen meeting context itself.
    /// </summary>
    public string? ProfileId
    {
        get { lock (gate) { return profileId; } }
    }

    public void Save(bool questionsEnabled, int intervalSeconds)
    {
        if (!SuggestionInterval.IsValidSeconds(intervalSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds), "Use um intervalo entre 30 e 600 segundos.");
        }

        lock (gate)
        {
            Persist(questionsEnabled, intervalSeconds, contextId, profileId);
            this.questionsEnabled = questionsEnabled;
            this.intervalSeconds = intervalSeconds;
        }
    }

    /// <summary>Chooses the meeting context; null means none.</summary>
    public void SaveContext(string? contextId)
    {
        contextId = string.IsNullOrWhiteSpace(contextId) ? null : contextId;
        lock (gate)
        {
            Persist(questionsEnabled, intervalSeconds, contextId, profileId);
            this.contextId = contextId;
        }
    }

    /// <summary>Chooses the resume for question mode; null means the one of the meeting context.</summary>
    public void SaveProfile(string? profileId)
    {
        profileId = string.IsNullOrWhiteSpace(profileId) ? null : profileId;
        lock (gate)
        {
            Persist(questionsEnabled, intervalSeconds, contextId, profileId);
            this.profileId = profileId;
        }
    }

    private void Persist(bool enabled, int? seconds, string? context, string? profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(new { questionsEnabled = enabled, intervalSeconds = seconds, contextId = context, profileId = profile }));
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.TryGetProperty("questionsEnabled", out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                questionsEnabled = enabled.GetBoolean();
            }

            if (root.TryGetProperty("intervalSeconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number
                && seconds.TryGetInt32(out var value) && SuggestionInterval.IsValidSeconds(value))
            {
                intervalSeconds = value;
            }

            if (root.TryGetProperty("contextId", out var context) && context.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(context.GetString()))
            {
                contextId = context.GetString();
            }

            if (root.TryGetProperty("profileId", out var profile) && profile.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(profile.GetString()))
            {
                profileId = profile.GetString();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException)
        {
            // An unreadable file means the defaults.
        }
    }
}
