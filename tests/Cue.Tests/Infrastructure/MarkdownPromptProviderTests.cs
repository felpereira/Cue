using Cue.Application;
using Cue.Application.Ports;
using Cue.Infrastructure.Prompts;
using Cue.Tests.Application;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Infrastructure;

public sealed class MarkdownPromptProviderTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"cue-prompts-{Guid.NewGuid():N}");
    private readonly ListLogger<MarkdownPromptProvider> logger = new();

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private MarkdownPromptProvider Create() => new(directory, logger);

    [Fact]
    public void SeedsMissingFilesWithTheDefaultPrompts()
    {
        var provider = Create();

        foreach (var name in new[] { "perguntas.md", "resumo.md", "notas-parciais.md", "melhoria.md", "resposta.md" })
        {
            Assert.Contains("<!--", File.ReadAllText(Path.Combine(directory, name)));
        }

        foreach (var kind in Enum.GetValues<PromptKind>())
        {
            Assert.Equal(PromptDefaults.For(kind), provider.Get(kind));
        }
    }

    [Fact]
    public void DoesNotOverwriteAnEditedFile()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "perguntas.md");
        File.WriteAllText(path, "meu prompt");

        var provider = Create();

        Assert.Equal("meu prompt", File.ReadAllText(path));
        Assert.Equal("meu prompt", provider.Get(PromptKind.Questions));
    }

    [Fact]
    public void ReadsTheFileAgainOnEveryUse()
    {
        var provider = Create();
        Assert.Equal(PromptDefaults.For(PromptKind.Summary), provider.Get(PromptKind.Summary));

        File.WriteAllText(Path.Combine(directory, "resumo.md"), "novo texto do resumo");

        Assert.Equal("novo texto do resumo", provider.Get(PromptKind.Summary));
    }

    [Fact]
    public void IgnoresHtmlComments()
    {
        var provider = Create();
        File.WriteAllText(
            Path.Combine(directory, "notas-parciais.md"),
            "<!-- nota para mim -->\nTexto\n<!--\nvárias\nlinhas\n-->final");

        Assert.Equal("Texto\nfinal", provider.Get(PromptKind.PartialNotes));
    }

    [Fact]
    public void EmptyFileFallsBackToTheDefaultAndWarns()
    {
        var provider = Create();
        File.WriteAllText(Path.Combine(directory, "perguntas.md"), "<!-- só um comentário -->\n  ");

        Assert.Equal(PromptDefaults.For(PromptKind.Questions), provider.Get(PromptKind.Questions));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("empty"));
    }

    [Fact]
    public void DeletedFileIsRecreatedWithTheDefault()
    {
        var provider = Create();
        var path = Path.Combine(directory, "resumo.md");
        File.Delete(path);

        Assert.Equal(PromptDefaults.For(PromptKind.Summary), provider.Get(PromptKind.Summary));
        Assert.True(File.Exists(path));
    }
}
