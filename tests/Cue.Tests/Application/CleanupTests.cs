using Cue.Application;

namespace Cue.Tests.Application;

public class CleanupTests
{
    [Theory]
    [InlineData("Obrigado.")]
    [InlineData("E aí.")]
    [InlineData("Muito obrigado!")]
    [InlineData("Legendas pela comunidade Amara.org")]
    [InlineData("  ")]
    public void RecognisesWhisperInventions(string text) => Assert.True(TranscriptionNoise.IsNoise(text));

    [Theory]
    [InlineData("Obrigado pela explicação sobre o Kubernetes.")]
    [InlineData("Eu trabalho com .NET e Azure.")]
    public void KeepsRealSpeech(string text) => Assert.False(TranscriptionNoise.IsNoise(text));

    [Theory]
    [InlineData("[Speaker 00:00:10] Olá, tudo bem?", "Olá, tudo bem?")]
    [InlineData("[CTO 00:02:05] Bom, prazer.", "Bom, prazer.")]
    [InlineData("Correção: Nós usamos Java.", "Nós usamos Java.")]
    [InlineData("Fala a corrigir corrigida: .NET, React.", ".NET, React.")]
    [InlineData("Eu uso [?] e Azure.", "Eu uso [?] e Azure.")]
    public async Task StripsInventedPrefixesAndLabels(string answer, string expected)
    {
        var improver = new SegmentImprover(new FakeLlm((_, _) => answer), new ListLogger<SegmentImprover>());

        Assert.Equal(expected, await improver.ImproveAsync("texto", CancellationToken.None));
    }

    [Fact]
    public void ExtractsTheFirstJsonObjectIgnoringTrailingBraces()
    {
        var json = JsonObjectExtractor.First("{\"a\":\"x}\",\"b\":{\"c\":1}}}");

        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("x}", document.RootElement.GetProperty("a").GetString());
    }
}
