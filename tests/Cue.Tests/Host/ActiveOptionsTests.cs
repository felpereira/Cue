using Cue.Application;
using Cue.Host;
using Cue.Infrastructure.Models;

namespace Cue.Tests.Host;

public class ActiveOptionsTests
{
    private static GeneralSettings Settings(bool enabled = true, int? seconds = null)
    {
        var settings = new GeneralSettings(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "general.json"));
        if (seconds is { } value)
        {
            settings.Save(enabled, value);
        }
        else if (!enabled)
        {
            settings.Save(false, 420);
        }

        return settings;
    }

    private static ActiveOptions Options(GeneralSettings settings, string savedWhisper = "w.bin", string savedLlm = "m:1b") =>
        new("w.bin", "m:1b", () => (savedWhisper, savedLlm), settings, 420, TranscriptDisplayMode.Both);

    [Fact]
    public void ShowsTheModelsTheImprovementAndTheQuestionInterval()
    {
        var text = Options(Settings(seconds: 120)).Describe(speechCount: 15, improvedCount: 12);

        Assert.Contains("Whisper: w.bin", text);
        Assert.Contains("LLM: m:1b", text);
        Assert.Contains("12 de 15 melhoradas", text);
        Assert.Contains("a cada 120 s", text);
        Assert.Contains("original e melhorada", text);
        Assert.DoesNotContain("reiniciar", text);
    }

    [Fact]
    public void ShowsRecordOnlyWhenQuestionsAreOff() =>
        Assert.Contains("desligadas", Options(Settings(enabled: false)).Describe(0, 0));

    [Fact]
    public void WarnsWhenNothingGetsImproved() =>
        Assert.Contains("confira o Ollama", Options(Settings()).Describe(speechCount: 4, improvedCount: 0));

    [Fact]
    public void WarnsThatANewChoiceNeedsARestart() =>
        Assert.Contains("reiniciar", Options(Settings(), savedWhisper: "outro.bin").Describe(0, 0));
}
