using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Tests.Application;

public class SuggestionCycleTests
{
    private static readonly Guid MeetingId = Guid.NewGuid();

    private sealed class HangingLlm : ILlmClient
    {
        public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return string.Empty;
        }
    }

    private sealed class Rig
    {
        public EventLog Log { get; } = new();
        public InMemoryRepository Repository { get; }
        public FakeNotifier Notifier { get; }
        public ListLogger<SuggestionCycle> Logger { get; } = new();

        public Rig()
        {
            Repository = new InMemoryRepository(Log);
            Notifier = new FakeNotifier(Log);
        }

        public SuggestionCycle CreateCycle(
            ILlmClient llm,
            TimeSpan? timeout = null,
            SessionFeed? feed = null,
            IPromptProvider? prompts = null,
            IImprovementFlush? flush = null,
            TimeSpan? flushTimeout = null) =>
            new(llm, Repository, Notifier, new FakeClock(), Logger, timeout ?? TimeSpan.FromSeconds(30), feed, prompts, flush, flushTimeout);

        public void AddSegment(string text, int offsetSeconds, AudioSource source = AudioSource.System, bool improved = true) =>
            Repository.Segments.Add(new TranscriptSegment(MeetingId, source, TimeSpan.FromSeconds(offsetSeconds), text, improved));
    }

    private static string Json(params string[] questions) =>
        "{\"perguntas\":[" + string.Join(",", questions.Select(q => $"\"{q}\"")) + "]}";

    [Fact]
    public async Task SendsSegmentsFromInterval()
    {
        var rig = new Rig();
        rig.AddSegment("As verticalizadas subiram", 10);
        rig.AddSegment("Vamos revisar o orçamento", 20, AudioSource.Me);
        var llm = new FakeLlm((_, _) => Json("O que são verticalizadas?"));
        var cycle = rig.CreateCycle(llm);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        rig.AddSegment("Segundo trecho novo", 400);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(2, llm.Requests.Count);
        Assert.Contains("As verticalizadas subiram", llm.Requests[0].User);
        Assert.Contains("[System 00:00:10]", llm.Requests[0].User);
        Assert.Contains("Vamos revisar o orçamento", llm.Requests[0].User);
        Assert.Contains("Segundo trecho novo", llm.Requests[1].User);
        Assert.DoesNotContain("As verticalizadas subiram", llm.Requests[1].User);
    }

    [Fact]
    public async Task WaitsForThePendingImprovementBeforeAsking()
    {
        var rig = new Rig();
        rig.AddSegment("texto cru da frase 15", 10, improved: false);
        var flush = new FakeImprovementFlush((_, _) =>
        {
            rig.Repository.Segments[0] = new TranscriptSegment(
                MeetingId, AudioSource.System, TimeSpan.FromSeconds(10), "Texto melhorado da frase 15.", isImproved: true);
            return Task.CompletedTask;
        });
        var llm = new FakeLlm((_, _) => Json("P?"));

        await rig.CreateCycle(llm, flush: flush).RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal([MeetingId], flush.Calls);
        var request = Assert.Single(llm.Requests);
        Assert.Contains("Texto melhorado da frase 15.", request.User);
        Assert.DoesNotContain("texto cru da frase 15", request.User);
    }

    [Fact]
    public async Task ProceedsWithTheImprovedSegmentsWhenTheImprovementTakesTooLong()
    {
        var rig = new Rig();
        rig.AddSegment("já melhorada", 5);
        rig.AddSegment("ainda crua", 9, improved: false);
        var flush = new FakeImprovementFlush(async (_, token) => await Task.Delay(Timeout.Infinite, token));
        var llm = new FakeLlm((_, _) => Json("P?"));

        await rig.CreateCycle(llm, flush: flush, flushTimeout: TimeSpan.FromMilliseconds(50))
            .RunAsync(MeetingId, CancellationToken.None);

        var request = Assert.Single(llm.Requests);
        Assert.Contains("já melhorada", request.User);
        Assert.DoesNotContain("ainda crua", request.User);
        Assert.Contains(rig.Logger.Entries, e => e.Level >= LogLevel.Warning && e.Message.Contains("timed out"));
    }

    [Fact]
    public async Task SendsOnlyImprovedSegmentsToTheLlm()
    {
        var rig = new Rig();
        rig.AddSegment("texto cru do whisper", 10, improved: false);
        rig.AddSegment("Texto melhorado pela IA.", 20);
        var llm = new FakeLlm((_, _) => Json("P?"));
        var cycle = rig.CreateCycle(llm);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        var request = Assert.Single(llm.Requests);
        Assert.Contains("Texto melhorado pela IA.", request.User);
        Assert.DoesNotContain("texto cru do whisper", request.User);
    }

    [Fact]
    public async Task OnlyNotImprovedSegmentsSkipsTheCycle()
    {
        var rig = new Rig();
        rig.AddSegment("texto cru", 10, improved: false);
        var llm = new FakeLlm((_, _) => Json("P?"));

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        Assert.Empty(llm.Requests);
        Assert.Empty(rig.Notifier.QuestionToasts);
    }

    [Fact]
    public async Task NoNewSegmentsSkipsCycle()
    {
        var rig = new Rig();
        var llm = new FakeLlm((_, _) => Json("Pergunta?"));
        var cycle = rig.CreateCycle(llm);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        rig.AddSegment("algo", 1);
        await cycle.RunAsync(MeetingId, CancellationToken.None);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Single(llm.Requests);
    }

    [Fact]
    public async Task UsesTheQuestionPromptFromTheProviderAtEveryCycle()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var current = "PROMPT-UM";
        var llm = new FakeLlm((_, _) => Json("P?"));
        var cycle = rig.CreateCycle(llm, prompts: new FakePromptProvider(kind => kind == PromptKind.Questions ? current : "outro"));

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        current = "PROMPT-DOIS";
        rig.AddSegment("mais texto", 500);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(["PROMPT-UM", "PROMPT-DOIS"], llm.Requests.Select(r => r.System));
    }

    [Fact]
    public async Task PromptNamesThreeCategories()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => Json("P?"));

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        var system = llm.Requests[0].System;
        Assert.Contains("jargão não explicado", system);
        Assert.Contains("premissa oculta", system);
        Assert.Contains("decisão sem responsável", system);
        Assert.Contains("português", system);
        Assert.Contains("3", system);
    }

    [Fact]
    public async Task ShowsAtMostThreeInOneToast()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => Json("Um?", "Dois?", "Três?", "Quatro?", "Cinco?"));

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        var toast = Assert.Single(rig.Notifier.QuestionToasts);
        Assert.Equal(["Um?", "Dois?", "Três?"], toast);
        Assert.Equal(3, rig.Repository.Questions.Count);
    }

    [Fact]
    public async Task PersistsBeforeToast()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => Json("Um?", "Dois?"));

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(["persist:Um?", "persist:Dois?", "toast"], rig.Log.Entries);
    }

    [Fact]
    public async Task PublishesQuestionsAfterPersisting()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var feed = new SessionFeed();
        var published = new List<(string Text, bool AlreadyPersisted)>();
        feed.QuestionAdded += question => published.Add((question.Text, rig.Repository.Questions.Contains(question)));
        var llm = new FakeLlm((_, _) => Json("Um?", "Dois?"));

        await rig.CreateCycle(llm, feed: feed).RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal([("Um?", true), ("Dois?", true)], published);
    }

    [Fact]
    public async Task DuplicateQuestionIsNotPublished()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var feed = new SessionFeed();
        var published = new List<string>();
        feed.QuestionAdded += question => published.Add(question.Text);
        var responses = new Queue<string>([Json("O que são verticalizadas?"), Json("  o QUE são verticalizadas!!", "Quem decide?")]);
        var cycle = rig.CreateCycle(new FakeLlm((_, _) => responses.Dequeue()), feed: feed);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        rig.AddSegment("mais texto", 500);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(["O que são verticalizadas?", "Quem decide?"], published);
    }

    [Fact]
    public async Task DropsDuplicateQuestion()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var responses = new Queue<string>([
            Json("O que são verticalizadas?"),
            Json("  o QUE são verticalizadas!!", "Quem é o responsável?"),
        ]);
        var llm = new FakeLlm((_, _) => responses.Dequeue());
        var cycle = rig.CreateCycle(llm);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        rig.AddSegment("mais texto", 500);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(["O que são verticalizadas?"], rig.Notifier.QuestionToasts[0]);
        Assert.Equal(["Quem é o responsável?"], rig.Notifier.QuestionToasts[1]);
        Assert.Equal(2, rig.Repository.Questions.Count);
    }

    [Fact]
    public async Task AllDuplicatesProduceNoToast()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => Json("Igual?", "igual"));
        var cycle = rig.CreateCycle(llm);

        await cycle.RunAsync(MeetingId, CancellationToken.None);
        rig.AddSegment("mais", 500);
        await cycle.RunAsync(MeetingId, CancellationToken.None);

        Assert.Single(rig.Notifier.QuestionToasts);
    }

    [Fact]
    public async Task LlmFailureSkipsCycle()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);

        await rig.CreateCycle(FakeLlm.Offline()).RunAsync(MeetingId, CancellationToken.None);

        Assert.Empty(rig.Notifier.QuestionToasts);
        Assert.Empty(rig.Repository.Questions);
        Assert.Contains(rig.Logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task LlmTimeoutSkipsCycle()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);

        await rig.CreateCycle(new HangingLlm(), TimeSpan.FromMilliseconds(50)).RunAsync(MeetingId, CancellationToken.None);

        Assert.Empty(rig.Notifier.QuestionToasts);
        Assert.Contains(rig.Logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task InvalidJsonSkipsCycle()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => "não é json");

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        Assert.Empty(rig.Notifier.QuestionToasts);
        Assert.Contains(rig.Logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task PunctuationOnlyQuestionIsDropped()
    {
        var rig = new Rig();
        rig.AddSegment("texto", 1);
        var llm = new FakeLlm((_, _) => Json("???", "Quem decide?"));

        await rig.CreateCycle(llm).RunAsync(MeetingId, CancellationToken.None);

        Assert.Equal(["Quem decide?"], Assert.Single(rig.Notifier.QuestionToasts));
    }
}
