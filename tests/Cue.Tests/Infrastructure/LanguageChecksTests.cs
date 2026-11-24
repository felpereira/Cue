using Cue.Application;
using Cue.Application.Ports;
using Cue.Infrastructure.Transcription;

namespace Cue.Tests.Infrastructure;

public class LanguageChecksTests
{
    private sealed class FakePrompts : IPromptProvider
    {
        private readonly Func<PromptKind, string> text;

        public FakePrompts(Func<PromptKind, string> text) => this.text = text;

        public string Get(PromptKind kind) => text(kind);
    }

    [Theory]
    [InlineData("ggml-base.bin", 0)]
    [InlineData("ggml-small.bin", 0)]
    [InlineData("ggml-base.en.bin", 1)]
    [InlineData("GGML-SMALL.EN.BIN", 1)]
    public async Task WhisperModelMustBeMultilingual(string file, int expectedProblems)
    {
        var problems = await new WhisperLanguageCheck(Path.Combine("models", file)).CheckAsync(CancellationToken.None);

        Assert.Equal(expectedProblems, problems.Count);
    }

    [Fact]
    public async Task BuiltInPromptsAreInBrazilianPortuguese()
    {
        var problems = await new PromptLanguageCheck(new FakePrompts(PromptDefaults.For)).CheckAsync(CancellationToken.None);

        Assert.Empty(problems);
    }

    [Fact]
    public async Task AnEnglishPromptIsReportedByFileName()
    {
        var prompts = new FakePrompts(kind => kind == PromptKind.Summary ? "Summarize the meeting." : PromptDefaults.For(kind));

        var problems = await new PromptLanguageCheck(prompts).CheckAsync(CancellationToken.None);

        Assert.Equal(["O prompt resumo.md não pede português do Brasil"], problems);
    }
}
