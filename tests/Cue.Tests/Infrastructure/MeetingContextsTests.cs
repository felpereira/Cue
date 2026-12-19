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
    public void ANewFolderGetsTheBuiltInContexts()
    {
        var contexts = new MeetingContexts(TempDirectory());

        var list = contexts.List();

        Assert.Equal(3, list.Count);
        Assert.Contains(list, c => c.Id == MeetingContexts.MyResumeId && c.Title.Contains("currículo"));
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
        Assert.Equal(2, second.List().Count);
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
        Assert.Equal(5, contexts.List().Count);
    }

    [Fact]
    public void TheResumeAndReadyAnswersAreReadApartAndStayOutOfThePrompts()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        File.WriteAllText(
            Path.Combine(directory, "eu.md"),
            "# Eu\r\nentrevista\r\n\r\n## Respostas prontas\r\n- salário: tanto\r\n\r\n## Outra seção\r\ngeral\r\n\r\n"
                + "## Currículo\r\n## Experiência\r\nLoja Exemplo\r\n## Formação\r\ncurso\r\n");
        var settings = Settings();
        settings.SaveContext("eu");

        var profile = new ContextualProfileSource(contexts, settings).Read()!;
        var prompt = new ContextualPromptProvider(new FixedPrompts(), contexts, settings).Get(PromptKind.Answer);

        Assert.Equal("- salário: tanto", profile.ReadyAnswers);
        Assert.StartsWith("## Experiência", profile.Resume);
        Assert.EndsWith("curso", profile.Resume);
        Assert.Contains("entrevista", prompt);
        Assert.Contains("geral", prompt);
        Assert.DoesNotContain("tanto", prompt);
        Assert.DoesNotContain("Loja Exemplo", prompt);
    }

    [Fact]
    public void TheVocabularyAlsoCarriesTheNamesOfTheResume()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        File.WriteAllText(
            Path.Combine(directory, "eu.md"),
            "# Eu\nVocabulário para transcrição: vaga, Docker\n## Currículo\nHabilidades: Docker, Redis, Terraform\n");

        Assert.Equal("vaga, Docker, Redis, Terraform", contexts.ReadVocabulary("eu"));
    }

    [Fact]
    public void TheEmptyResumeContextHasNothingPersonalYet()
    {
        var contexts = new MeetingContexts(TempDirectory());

        Assert.Null(contexts.ReadProfile(MeetingContexts.MyResumeId));
        Assert.Null(contexts.ReadProfile(MeetingContexts.JobInterviewId));
        Assert.DoesNotContain("Currículo", contexts.Read(MeetingContexts.MyResumeId));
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
    public void OnlyTheAnswerPromptUsesTheContextAsFacts()
    {
        var contexts = new MeetingContexts(TempDirectory());
        var settings = Settings();
        settings.SaveContext(MeetingContexts.TechnicalMeetingId);
        var provider = new ContextualPromptProvider(new FixedPrompts(), contexts, settings);

        Assert.Contains("Só é fato sobre quem vai responder", provider.Get(PromptKind.Answer));
        Assert.DoesNotContain("Só é fato sobre quem vai responder", provider.Get(PromptKind.Questions));
        Assert.Contains("só para entender o assunto", provider.Get(PromptKind.Questions));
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

    private static void WriteContext(string directory, string id, string text) =>
        File.WriteAllText(Path.Combine(directory, id + ".md"), text);

    [Fact]
    public void ARealResumeMakesAContextCountAsHavingAProfile()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        WriteContext(directory, "eu", "# Eu\n## Currículo\nLoja Exemplo - Desenvolvedor (2022)\n");

        var list = contexts.List();

        Assert.True(list.Single(c => c.Id == "eu").HasProfile);
        Assert.False(list.Single(c => c.Id == MeetingContexts.JobInterviewId).HasProfile);
        Assert.False(list.Single(c => c.Id == MeetingContexts.MyResumeId).HasProfile);
    }

    [Fact]
    public void TheResumeChosenApartAnswersWhateverTheMeetingContextIs()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        WriteContext(directory, "eu", "# Eu\n## Currículo\nLoja Exemplo - Desenvolvedor (2022)\n- Migrei serviços para Kubernetes.\n");
        var settings = Settings();
        settings.SaveContext(MeetingContexts.JobInterviewId);
        var source = new ContextualProfileSource(contexts, settings);

        Assert.Null(source.Read());

        settings.SaveProfile("eu");

        Assert.Contains("Loja Exemplo", source.Read()!.Resume);
        Assert.Equal(MeetingContexts.JobInterviewId, settings.ContextId);
    }

    [Fact]
    public void WithoutAChoiceApartTheResumeOfTheMeetingContextIsUsed()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        WriteContext(directory, "eu", "# Eu\n## Currículo\nLoja Exemplo - Desenvolvedor (2022)\n");
        WriteContext(directory, "outro", "# Outro\n## Currículo\nBanco Exemplo - Analista (2019)\n");
        var settings = Settings();
        settings.SaveContext("eu");
        var source = new ContextualProfileSource(contexts, settings);

        Assert.Contains("Loja Exemplo", source.Read()!.Resume);

        settings.SaveProfile("outro");
        Assert.Contains("Banco Exemplo", source.Read()!.Resume);

        settings.SaveProfile(null);
        Assert.Contains("Loja Exemplo", source.Read()!.Resume);
    }

    [Fact]
    public void AChosenFileThatLostItsResumeFallsBackToTheContextAndTheWindowAgrees()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        WriteContext(directory, "eu", "# Meu currículo\n## Currículo\nLoja Exemplo - Desenvolvedor (2022)\n");
        WriteContext(directory, "vazio", "# Vazio\nsó texto\n");
        var settings = Settings();
        settings.SaveContext("eu");
        settings.SaveProfile("vazio");
        var source = new ContextualProfileSource(contexts, settings);

        Assert.Contains("Loja Exemplo", source.Read()!.Resume);
        Assert.Equal("Currículo: Meu currículo", source.Describe());
    }

    [Fact]
    public void TheWindowSaysWhenThereIsNoResumeAndWhereOneIs()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        var settings = Settings();
        settings.SaveContext(MeetingContexts.JobInterviewId);
        var source = new ContextualProfileSource(contexts, settings);

        Assert.StartsWith("Sem currículo.", source.Describe());
        Assert.Contains("Contexto da reunião", source.Describe());

        WriteContext(directory, "eu", "# Meu currículo\n## Currículo\nLoja Exemplo - Desenvolvedor (2022)\n");

        Assert.Equal("Sem currículo. \"Meu currículo\" tem um: escolha em Currículo, no menu da bandeja.", source.Describe());
    }

    [Fact]
    public void TheVocabularyTakesTheNamesOfTheResumeInUseNotOnlyOfTheContext()
    {
        var directory = TempDirectory();
        var contexts = new MeetingContexts(directory);
        WriteContext(directory, "reuniao", "# Reunião\nVocabulário para transcrição: vaga, CLT\n");
        WriteContext(directory, "eu", "# Eu\n## Currículo\nHabilidades: Docker, Redis, Terraform\n");

        Assert.Equal("vaga, CLT", contexts.ReadVocabulary("reuniao"));
        Assert.Equal("vaga, CLT, Docker, Redis, Terraform", contexts.ReadVocabulary("reuniao", "eu"));
        Assert.Equal("Docker, Redis, Terraform", contexts.ReadVocabulary(null, "eu"));
        Assert.Equal("vaga, CLT", contexts.ReadVocabulary("reuniao", "apagado"));
        Assert.Null(contexts.ReadVocabulary(null, null));
    }

    [Fact]
    public void TheChosenResumeSurvivesARestartAndAnOldFileWithoutItStillLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "general.json");
        var settings = new GeneralSettings(path);
        settings.SaveContext("entrevista-de-emprego");
        settings.SaveProfile("meu-curriculo");
        settings.Save(questionsEnabled: false, intervalSeconds: 90);

        var reloaded = new GeneralSettings(path);

        Assert.Equal("meu-curriculo", reloaded.ProfileId);
        Assert.Equal("entrevista-de-emprego", reloaded.ContextId);
        Assert.Equal(90, reloaded.IntervalSeconds);

        File.WriteAllText(path, "{\"questionsEnabled\":true,\"intervalSeconds\":180,\"contextId\":\"entrevista-de-emprego\"}");
        var old = new GeneralSettings(path);

        Assert.Null(old.ProfileId);
        Assert.Equal("entrevista-de-emprego", old.ContextId);

        reloaded.SaveProfile(null);
        Assert.Null(new GeneralSettings(path).ProfileId);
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
