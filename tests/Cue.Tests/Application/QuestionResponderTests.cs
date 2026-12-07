using System.Runtime.CompilerServices;
using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;

namespace Cue.Tests.Application;

public class QuestionResponderTests
{
    private sealed class ScriptedTranscriber : ITranscriber
    {
        public Queue<string> Texts { get; } = new();

        public bool IsAvailable => true;

        // Silence is the warm-up call; only real audio consumes a scripted text.
        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
            Task.FromResult(pcm16kMono.Span.IndexOfAnyExcept((short)0) < 0 ? string.Empty : Texts.Dequeue());
    }

    private sealed class FakeStreamingLlm : IStreamingLlmClient
    {
        public List<string> Requests { get; } = new();
        public List<string> Primed { get; } = new();
        public List<string> Cancelled { get; } = new();

        /// <summary>While set, answers stop after the first word until it completes.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public bool Offline { get; set; }

        public async IAsyncEnumerable<string> StreamAsync(
            string systemPrompt, string userPrompt, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (Offline)
            {
                throw new LlmUnavailableException("offline");
            }

            int number;
            lock (Requests)
            {
                Requests.Add(userPrompt);
                number = Requests.Count;
            }

            yield return $"Resposta {number}";
            if (Hold is { } hold)
            {
                try
                {
                    await hold.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    lock (Cancelled)
                    {
                        Cancelled.Add(userPrompt);
                    }

                    throw;
                }
            }

            yield return " pronta.";
        }

        public Task PrimeAsync(string systemPrompt, string userPrefix, CancellationToken cancellationToken)
        {
            lock (Primed)
            {
                Primed.Add(userPrefix);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FixedProfile(PersonalProfile profile) : IProfileSource
    {
        public PersonalProfile? Read() => profile;
    }

    private static readonly PersonalProfile Resume = new(
        "pretensão salarial: Busco a faixa do mercado.",
        "Loja Exemplo - Desenvolvedor (2022)\n- Migrei serviços para Kubernetes.");

    private sealed class Rig
    {
        private double now;

        public Rig(bool on = true, PersonalProfile? profile = null)
        {
            Feed.AnswerAdded += Published.Add;
            Responder = new QuestionResponder(
                Mode, Transcriber, Llm, Repository, Clock, new ListLogger<QuestionResponder>(), Feed, runWorker: false,
                profiles: profile is null ? null : new FixedProfile(profile));
            Responder.Begin(MeetingId, Clock.UtcNow);
            if (on)
            {
                Mode.TurnOn();
            }
        }

        public Guid MeetingId { get; } = Guid.NewGuid();
        public QuestionMode Mode { get; } = new();
        public ScriptedTranscriber Transcriber { get; } = new();
        public FakeStreamingLlm Llm { get; } = new();
        public InMemoryRepository Repository { get; } = new();
        public FakeClock Clock { get; } = new();
        public SessionFeed Feed { get; } = new();
        public List<QuestionAnswer> Published { get; } = new();
        public QuestionResponder Responder { get; }

        public Task Asks(double seconds) => PlayAsync(seconds, AudioSource.System);

        public Task Speaks(double seconds) => PlayAsync(seconds, AudioSource.Me);

        public Task Waits(double seconds) => PlayAsync(seconds, null);

        private async Task PlayAsync(double seconds, AudioSource? source)
        {
            for (var i = 0; i < (int)Math.Round(seconds * 10); i++)
            {
                now += 0.1;
                Clock.UtcNow += TimeSpan.FromSeconds(0.1);
                if (source is { } from)
                {
                    Responder.Push(from, Enumerable.Repeat((short)3000, 1600).ToArray(), TimeSpan.FromSeconds(now));
                }

                await Responder.ProcessPendingAsync();
            }
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task AnswersAtThePauseAndKeepsTheAnswerWhenTheParticipantSpeaks()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Qual é a diferença entre processo e thread?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal("Resposta 1 pronta.", rig.Responder.Current.Answer);
        Assert.Equal("Qual é a diferença entre processo e thread?", rig.Responder.Current.Question);
        Assert.Empty(rig.Repository.Answers);
        var segment = Assert.Single(rig.Repository.Segments);
        Assert.Equal(AudioSource.System, segment.Source);

        await rig.Speaks(1.5);

        var answer = Assert.Single(rig.Repository.Answers);
        Assert.Equal("Resposta 1 pronta.", answer.Text);
        Assert.Equal(segment.StartOffset, answer.Offset);
        Assert.Equal(rig.MeetingId, answer.MeetingId);
        Assert.Equal(answer, Assert.Single(rig.Published));
    }

    [Fact]
    public async Task StartsOverWithTheWholeQuestionWhenTheSpeechGoesOn()
    {
        var rig = new Rig();
        rig.Llm.Hold = new TaskCompletionSource();
        rig.Transcriber.Texts.Enqueue("Como você usaria injeção de dependência");
        rig.Transcriber.Texts.Enqueue("em uma API?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await Until(() => rig.Responder.Current.Answer == "Resposta 1");
        await rig.Asks(1);
        await Until(() => rig.Llm.Cancelled.Count == 1);

        // The earlier text stays on screen until the new answer starts.
        Assert.Equal(AnswerState.Listening, rig.Responder.Current.State);
        Assert.Equal("Resposta 1", rig.Responder.Current.Answer);

        await rig.Waits(0.5);
        await Until(() => rig.Llm.Requests.Count == 2);
        rig.Llm.Hold.SetResult();
        await rig.Responder.WaitForAnswerAsync();

        Assert.EndsWith("Como você usaria injeção de dependência em uma API?", rig.Llm.Requests[1]);
        Assert.Equal("Resposta 2 pronta.", rig.Responder.Current.Answer);
        Assert.Equal(2, rig.Repository.Segments.Count);
    }

    [Fact]
    public async Task AFinishedAnswerIsNotRewrittenByAShortOk()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("O que é uma API REST?");
        rig.Transcriber.Texts.Enqueue("tá");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Asks(0.5);
        await rig.Waits(0.5);

        Assert.Single(rig.Llm.Requests);
        Assert.Equal("Resposta 1 pronta.", rig.Responder.Current.Answer);
        Assert.Equal(AnswerState.Ready, rig.Responder.Current.State);
    }

    [Theory]
    [InlineData("Entendi bastante.", 0)]
    [InlineData("E por quê?", 1)]
    public async Task AShortSpeechIsAnsweredOnlyWhenItIsAQuestion(string text, int answers)
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue(text);

        await rig.Asks(0.8);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal(answers, rig.Llm.Requests.Count);
    }

    [Fact]
    public async Task AFollowUpCarriesTheLastExchangeAndItIsReadAhead()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Você já usou Kafka?");
        rig.Transcriber.Texts.Enqueue("Em qual projeto foi isso?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Speaks(1.5);
        await Until(() => rig.Llm.Primed.Any(prefix => prefix.Contains("Você já usou Kafka?")));
        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Contains("Pergunta: Você já usou Kafka?", rig.Llm.Requests[1]);
        Assert.Contains("Resposta dada: Resposta 1 pronta.", rig.Llm.Requests[1]);
        Assert.EndsWith("Pergunta de agora: Em qual projeto foi isso?", rig.Llm.Requests[1]);
    }

    [Fact]
    public async Task AReadyAnswerAppearsAtOnceAsWrittenAndIsStored()
    {
        var rig = new Rig(profile: Resume);
        rig.Transcriber.Texts.Enqueue("Qual é a sua pretensão salarial?");

        await rig.Asks(2);
        await rig.Waits(0.5);

        Assert.Equal("Busco a faixa do mercado.", rig.Responder.Current.Answer);
        Assert.Equal(AnswerState.Ready, rig.Responder.Current.State);
        Assert.Contains("Resposta pronta", rig.Responder.Current.Basis);
        Assert.Empty(rig.Llm.Requests);

        await rig.Speaks(1.5);

        Assert.Equal("Busco a faixa do mercado.", Assert.Single(rig.Repository.Answers).Text);
    }

    [Fact]
    public async Task TheResumeLinesGoWithTheQuestionAreShownAndFollowTheFollowUp()
    {
        var rig = new Rig(profile: Resume);
        rig.Transcriber.Texts.Enqueue("Você já usou Kubernetes?");
        rig.Transcriber.Texts.Enqueue("E como foi isso?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Contains("Trecho do meu currículo:\nLoja Exemplo", rig.Llm.Requests[0]);
        Assert.DoesNotContain("Você não sabe nada", rig.Llm.Requests[0]);
        Assert.Contains("Migrei serviços", rig.Responder.Current.Basis);

        await rig.Speaks(1.5);
        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Contains("Pergunta: Você já usou Kubernetes?", rig.Llm.Requests[1]);
        Assert.Contains("Migrei serviços", rig.Llm.Requests[1]);
    }

    [Fact]
    public async Task ANewSubjectCarriesNeitherTheLastExchangeNorExperience()
    {
        var rig = new Rig(profile: Resume);
        rig.Transcriber.Texts.Enqueue("Você já usou Kubernetes?");
        rig.Transcriber.Texts.Enqueue("Você tem experiência com React?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Speaks(1.5);
        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.StartsWith("Você não sabe nada sobre o meu passado.", rig.Llm.Requests[1]);
        Assert.DoesNotContain("Kubernetes", rig.Llm.Requests[1]);
        Assert.Equal("Nada sobre isso no seu currículo.", rig.Responder.Current.Basis);
    }

    [Fact]
    public async Task EndingTheCaptureStoresWhatWasStillBeingSaid()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Para encerrar, alguma dúvida?");
        await rig.Asks(2);

        await rig.Responder.EndAsync();

        Assert.Equal("Para encerrar, alguma dúvida?", Assert.Single(rig.Repository.Segments).Text);
        Assert.Empty(rig.Llm.Requests);
        Assert.False(rig.Responder.IsListening);
    }

    [Fact]
    public async Task AnUnreachableModelIsShownInTheState()
    {
        var rig = new Rig();
        rig.Llm.Offline = true;
        rig.Transcriber.Texts.Enqueue("O que é um índice?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal(AnswerState.Unavailable, rig.Responder.Current.State);
    }

    [Fact]
    public async Task WithTheModeOffNothingIsTranscribedOrAnswered()
    {
        var rig = new Rig(on: false);

        await rig.Asks(2);
        await rig.Waits(0.5);

        Assert.False(rig.Responder.IsListening);
        Assert.Empty(rig.Repository.Segments);
        Assert.Empty(rig.Llm.Requests);
        Assert.Equal(AnswerState.Off, rig.Responder.Current.State);
    }

    [Fact]
    public async Task TheMicrophoneWaitsOnlyWhileAQuestionIsBeingHeard()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("O que é cache?");

        await rig.Asks(1);
        var waiting = rig.Responder.WaitUntilQuietAsync(CancellationToken.None);
        Assert.False(waiting.IsCompleted);

        await rig.Waits(0.5);

        await waiting.WaitAsync(TimeSpan.FromSeconds(2));
    }
}
