using Cue.Infrastructure.Models;

namespace Cue.Tests.Infrastructure;

public class ModelSettingsTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "models.json");

    [Fact]
    public void NoFileMeansNoChoice()
    {
        var settings = new ModelSettings(TempFile());

        Assert.Null(settings.Whisper);
        Assert.Null(settings.Llm);
    }

    [Fact]
    public void SavedChoiceIsReadBack()
    {
        var settings = new ModelSettings(TempFile());

        settings.Save(ModelTier.Advanced, ModelTier.Simple);

        Assert.Equal(ModelTier.Advanced, settings.Whisper);
        Assert.Equal(ModelTier.Simple, settings.Llm);
    }

    [Fact]
    public void CorruptFileMeansNoChoice()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");

        var settings = new ModelSettings(path);

        Assert.Null(settings.Whisper);
        Assert.Null(settings.Llm);
    }

    [Fact]
    public void AnUnknownTierMeansNoChoice()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"whisper":"99","llm":"huge"}""");

        var settings = new ModelSettings(path);

        Assert.Null(settings.Whisper);
        Assert.Null(settings.Llm);
    }

    [Fact]
    public void EachCatalogHasThreeProfilesAndAnyPairFitsTheBudget()
    {
        Assert.Equal(3, ModelCatalog.Whisper.Count);
        Assert.Equal(3, ModelCatalog.Llm.Count);
        foreach (var whisper in ModelCatalog.Whisper)
        {
            foreach (var llm in ModelCatalog.Llm)
            {
                Assert.True(ModelCatalog.TotalRamGb(whisper, llm) <= ModelCatalog.RamBudgetGb);
            }
        }
    }

    [Fact]
    public void WhisperProfilesAreMultilingual()
    {
        Assert.DoesNotContain(ModelCatalog.Whisper, p => p.FileName.Contains(".en.", StringComparison.OrdinalIgnoreCase));
    }
}

public class GeneralSettingsTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "general.json");

    [Fact]
    public void DefaultsGenerateQuestionsWithTheConfiguredInterval()
    {
        var settings = new GeneralSettings(TempFile());

        Assert.True(settings.QuestionsEnabled);
        Assert.Null(settings.IntervalSeconds);
    }

    [Fact]
    public void SavedValuesApplyNowAndAfterReload()
    {
        var path = TempFile();
        var settings = new GeneralSettings(path);

        settings.Save(questionsEnabled: false, intervalSeconds: 120);

        Assert.False(settings.QuestionsEnabled);
        Assert.Equal(120, settings.IntervalSeconds);
        var reloaded = new GeneralSettings(path);
        Assert.False(reloaded.QuestionsEnabled);
        Assert.Equal(120, reloaded.IntervalSeconds);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(601)]
    public void AnIntervalOutsideTheRangeIsRejected(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GeneralSettings(TempFile()).Save(true, seconds));

    [Fact]
    public void AnInvalidSavedIntervalFallsBackToTheDefault()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"questionsEnabled":false,"intervalSeconds":5}""");

        var settings = new GeneralSettings(path);

        Assert.False(settings.QuestionsEnabled);
        Assert.Null(settings.IntervalSeconds);
    }
}
