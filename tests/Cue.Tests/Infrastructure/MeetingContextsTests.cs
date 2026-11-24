using Cue.Application.Ports;
using Cue.Infrastructure.Contexts;
using Cue.Infrastructure.Models;

namespace Cue.Tests.Infrastructure;

public class MeetingContextsTests
{
    private sealed class FixedPrompts : IPromptProvider
    {
        public string Get(PromptKind kind) => $"prompt {kind}";
    }

    private static string TempDirectory() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    private static GeneralSettings Settings() =>
        new(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "general.json"));

    [Fact]
    public void ANewFolderGetsTheTwoBuiltInContexts()
    {
        var contexts = new MeetingContexts(TempDirectory());

        var list = contexts.List();

        Assert.Equal(2, list.Count);
        Assert.Contains(list, c => c.Id == MeetingContexts.JobInterviewId && c.Title == "Entrevista de emprego");
        Assert.Contains(list, c => c.Id == MeetingContexts.TechnicalMeetingId && c.Title.Contains("arquitetura"));
    }

    [Fact]
    public void BuiltInContextsAreInPortugueseAndCarryNoComment()
    {
        var contexts = new MeetingContexts(TempDirectory());

        foreach (var info in contexts.List())
        {
            var text = contexts.Read(info.Id)!;
            Assert.DoesNotContain("<!--", text);
            Assert.Contains("português", text);
        }
    }

    [Fact]
    public void ExistingFilesAreNeverOverwrittenAndDeletedDefaultsStayDeleted()
    {
        var directory = TempDirectory();
        var first = new MeetingContexts(directory);
        File.WriteAllText(Path.Combine(directory, MeetingContexts.JobInterviewId + ".md"), "# Meu texto\nminha entrevista");
        File.Delete(Path.Combine(directory, MeetingContexts.TechnicalMeetingId + ".md"));

        var second = new MeetingContexts(directory);

        Assert.Equal("# Meu texto\nminha entrevista", second.Read(MeetingContexts.JobInterviewId));
        Assert.Single(second.List());
        Assert.NotNull(first);
    }

    [Fact]
    public void ANewContextCanBeCreatedAndShowsUpInTheList()
    {
        var contexts = new MeetingContexts(TempDirectory());

        var path = contexts.CreateNew();
        var second = contexts.CreateNew();

        Assert.True(File.Exists(path));
        Assert.NotEqual(path, second);
        Assert.Equal(4, contexts.List().Count);
    }

    [Theory]
    [InlineData("../general")]
    [InlineData("..\\general")]
    [InlineData("pasta/arquivo")]
    [InlineData("")]
    [InlineData(null)]
    public void AnIdThatIsNotABareFileNameReadsNothing(string? id)
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(directory)!, "general.md"), "segredo");

        Assert.Null(contexts.Read(id));
    }

    [Fact]
    public void ThePromptCarriesTheChosenContextAndIsUnchangedWithoutOne()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        var settings = Settings();
        var provider = new ContextualPromptProvider(new FixedPrompts(), contexts, settings);

        Assert.Equal("prompt Improvement", provider.Get(PromptKind.Improvement));

        settings.SaveContext(MeetingContexts.TechnicalMeetingId);
        var withContext = provider.Get(PromptKind.Improvement);

        Assert.StartsWith("prompt Improvement", withContext);
        Assert.Contains("Kafka", withContext);

        settings.SaveContext(null);
        Assert.Equal("prompt Improvement", provider.Get(PromptKind.Improvement));
    }

    [Fact]
    public void BuiltInContextsCarryAShortVocabularyForTheTranscription()
    {
        var contexts = new MeetingContexts(TempDirectory());

        var technical = contexts.ReadVocabulary(MeetingContexts.TechnicalMeetingId);
        var interview = contexts.ReadVocabulary(MeetingContexts.JobInterviewId);

        Assert.Contains("Kafka", technical);
        Assert.Contains("pretensão salarial", interview);
        Assert.True(technical!.Length <= 500);
        Assert.DoesNotContain("Vocabulário", technical);
    }

    [Fact]
    public void VocabularyIsReadFromItsLineIsCappedAndNullWhenAbsent()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        var many = string.Join(", ", Enumerable.Range(1, 200).Select(n => $"termo{n}"));
        File.WriteAllText(Path.Combine(directory, "a.md"), $"# A\nvocabulário PARA transcrição: um, dois ,  três.\n");
        File.WriteAllText(Path.Combine(directory, "b.md"), $"# B\n<!-- Vocabulário para transcrição: escondido -->\nsó texto");
        File.WriteAllText(Path.Combine(directory, "c.md"), $"Vocabulário para transcrição: {many}");

        Assert.Equal("um, dois, três", contexts.ReadVocabulary("a"));
        Assert.Null(contexts.ReadVocabulary("b"));
        var capped = contexts.ReadVocabulary("c")!;
        Assert.True(capped.Length <= 500);
        Assert.EndsWith("termo" + (capped.Split(',').Length), capped);
        Assert.Null(contexts.ReadVocabulary("../a"));
        Assert.Null(contexts.ReadVocabulary(null));
    }

    [Fact]
    public void AMissingContextFileLeavesThePromptUnchanged()
    {
        var settings = Settings();
        settings.SaveContext("apagado");
        var provider = new ContextualPromptProvider(new FixedPrompts(), new MeetingContexts(TempDirectory()), settings);

        Assert.Equal("prompt Questions", provider.Get(PromptKind.Questions));
    }

    [Fact]
    public void TheChosenContextSurvivesARestartAndOtherSettingsKeepIt()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "general.json");
        var settings = new GeneralSettings(path);
        settings.SaveContext("entrevista-de-emprego");

        settings.Save(questionsEnabled: false, intervalSeconds: 90);
        var reloaded = new GeneralSettings(path);

        Assert.Equal("entrevista-de-emprego", reloaded.ContextId);
        Assert.False(reloaded.QuestionsEnabled);
        Assert.Equal(90, reloaded.IntervalSeconds);
    }
}
