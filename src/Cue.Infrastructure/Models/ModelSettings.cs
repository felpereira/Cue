using System.Text.Json;

namespace Cue.Infrastructure.Models;

/// <summary>
/// Remembers which Whisper and which LLM profile the user picked. No saved choice (or an unreadable file)
/// means "use appsettings.json as is".
/// </summary>
public sealed class ModelSettings
{
    private readonly string path;

    public ModelSettings(string path) => this.path = path;

    public ModelTier? Whisper => Read("whisper");

    public ModelTier? Llm => Read("llm");

    public void Save(ModelTier whisper, ModelTier llm)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new { whisper = whisper.ToString(), llm = llm.ToString() }));
    }

    private ModelTier? Read(string property)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var text = document.RootElement.TryGetProperty(property, out var value) ? value.GetString() : null;
            return Enum.TryParse<ModelTier>(text, ignoreCase: true, out var tier) && Enum.IsDefined(tier) ? tier : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException)
        {
            return null;
        }
    }
}
