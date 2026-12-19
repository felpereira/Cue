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
    [InlineData("[Música]", "")]
    [InlineData("[ Silence ]", "")]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData("(música)", "")]
    [InlineData("♪ ♪ ♪", "")]
    [InlineData("C, C, C, C", "C")]
    [InlineData("Como funciona o [Música] garbage collector ?", "Como funciona o garbage collector?")]
    [InlineData("Sim, sim, sim, sim, sim, claro.", "Sim, claro.")]
    [InlineData("Não, não, não.", "Não, não, não.")]
    [InlineData("Eu uso (que é bem rápido) o Kubernetes.", "Eu uso (que é bem rápido) o Kubernetes.")]
    [InlineData("Como você usaria Kafka?", "Como você usaria Kafka?")]
    public void AnnotationsAndLoopsAreRemovedAndSpeechIsKept(string text, string expected) =>
        Assert.Equal(expected, TranscriptionNoise.StripAnnotations(text));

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
