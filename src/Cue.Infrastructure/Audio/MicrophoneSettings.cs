using System.Text.Json;

namespace Cue.Infrastructure.Audio;

/// <summary>Remembers which microphone the user picked. No saved id means "the Windows default".</summary>
public sealed class MicrophoneSettings
{
    private readonly string path;

    public MicrophoneSettings(string path) => this.path = path;

    public string? DeviceId
    {
        get
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var id = document.RootElement.TryGetProperty("deviceId", out var value) ? value.GetString() : null;
                return string.IsNullOrWhiteSpace(id) ? null : id;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }
    }

    public void Save(string? deviceId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new { deviceId }));
    }
}
