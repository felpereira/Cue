using Cue.Application;
using Cue.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class SegmentImproverTests
{
    private sealed class HangingLlm : ILlmClient
    {
        public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return string.Empty;
        }
    }

    [Fact]
    public async Task SendsTheRawTextWithTheImprovementPromptAndReturnsTheCorrectedText()
    {
        var llm = new FakeLlm((_, _) => "  O conflito no Irã continua.  ");
        var prompts = new FakePromptProvider(kind => kind == PromptKind.Improvement ? "PROMPT-MELHORIA" : "outro");
        var improver = new SegmentImprover(llm, new ListLogger<SegmentImprover>(), prompts);

        var improved = await improver.ImproveAsync("o conflito no irais continua", CancellationToken.None);

        Assert.Equal("O conflito no Irã continua.", improved);
        Assert.Equal(("PROMPT-MELHORIA", "o conflito no irais continua"), Assert.Single(llm.Requests));
    }

    [Fact]
    public async Task UsesTheBuiltInPromptWhenThereIsNoProvider()
    {
        var llm = new FakeLlm((_, _) => "Texto.");
        var improver = new SegmentImprover(llm, new ListLogger<SegmentImprover>());

        await improver.ImproveAsync("texto", CancellationToken.None);

        Assert.Equal(PromptDefaults.For(PromptKind.Improvement), Assert.Single(llm.Requests).System);
    }

    [Fact]
    public async Task ReturnsNullAndLogsWhenTheLlmIsUnavailable()
    {
        var logger = new ListLogger<SegmentImprover>();
        var improver = new SegmentImprover(FakeLlm.Offline(), logger);

        var improved = await improver.ImproveAsync("texto", CancellationToken.None);

        Assert.Null(improved);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task ReturnsNullWhenTheAnswerIsEmpty()
    {
        var improver = new SegmentImprover(new FakeLlm((_, _) => "   "), new ListLogger<SegmentImprover>());

        Assert.Null(await improver.ImproveAsync("texto", CancellationToken.None));
    }

    [Fact]
    public async Task ReturnsNullWhenTheLlmTimesOut()
    {
        var improver = new SegmentImprover(
            new HangingLlm(), new ListLogger<SegmentImprover>(), timeout: TimeSpan.FromMilliseconds(50));

        Assert.Null(await improver.ImproveAsync("texto", CancellationToken.None));
    }
}
