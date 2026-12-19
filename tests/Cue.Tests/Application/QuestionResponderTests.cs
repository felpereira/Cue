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

        /// <summary>What the responder said came before each piece, in order.</summary>
        public List<string?> Previous { get; } = new();

        public bool IsAvailable => true;

        // Silence is the warm-up call; only real audio consumes a scripted text.
        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
            Task.FromResult(pcm16kMono.Span.IndexOfAnyExcept((short)0) < 0 ? string.Empty : Texts.Dequeue());

        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, string? previousText, CancellationToken cancellationToken)
        {
            if (pcm16kMono.Span.IndexOfAnyExcept((short)0) >= 0)
            {
                Previous.Add(previousText);
            }

            return TranscribeAsync(pcm16kMono, cancellationToken);
        }
    }

    private sealed class FakeStreamingLlm : IStreamingLlmClient
    {
        public List<string> Requests { get; } = new();
        public List<string> Primed { get; } = new();
        public List<string> Cancelled { get; } = new();

        /// <summary>While set, answers stop after the first words until it completes.</summary>
        public TaskCompletionSource? Hold { get; set; }

        /// <summary>The pieces of the answer to the request with that number, instead of the usual one.</summary>
        public Func<int, string[]>? Script { get; set; }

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

            if (Script is { } script)
            {
                foreach (var piece in script(number))
                {
                    yield return piece;
                    await Task.Yield();
                }

                yield break;
            }

            // Four words, so the first piece is already shown: a shorter start is held back until it can be checked.
            yield return $"Resposta {number} do modelo";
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
                Mode, Transcriber, Llm, Repository, Clock, Logger, Feed, runWorker: false,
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
        public ListLogger<QuestionResponder> Logger { get; } = new();
        public List<QuestionAnswer> Published { get; } = new();
        public QuestionResponder Responder { get; }

        public Task Asks(double seconds) => PlayAsync(seconds, AudioSource.System);

        public Task Speaks(double seconds) => PlayAsync(seconds, AudioSource.Me);

        public Task Waits(double seconds) => PlayAsync(seconds, null);

        /// <summary>Silence long enough for a question without a mark to be taken as finished.</summary>
        public async Task WaitsToConfirm()
        {
            await Waits(0.5);
            await Waits(0.6);
        }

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

        Assert.Equal("Resposta 1 do modelo pronta.", rig.Responder.Current.Answer);
        Assert.Equal("Qual é a diferença entre processo e thread?", rig.Responder.Current.Question);
        Assert.Empty(rig.Repository.Answers);
        var segment = Assert.Single(rig.Repository.Segments);
        Assert.Equal(AudioSource.System, segment.Source);

        await rig.Speaks(1.5);

        var answer = Assert.Single(rig.Repository.Answers);
        Assert.Equal("Resposta 1 do modelo pronta.", answer.Text);
        Assert.Equal("Qual é a diferença entre processo e thread?", answer.Question);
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
        await rig.WaitsToConfirm();
        await Until(() => rig.Responder.Current.Answer == "Resposta 1 do modelo");
        await rig.Asks(1);
        await Until(() => rig.Llm.Cancelled.Count == 1);

        // The earlier text stays on screen, grey, until the new answer starts.
        Assert.Equal(AnswerState.Listening, rig.Responder.Current.State);
        Assert.Equal("Resposta 1 do modelo", rig.Responder.Current.Answer);
        Assert.True(rig.Responder.Current.Stale);

        await rig.Waits(0.5);
        await Until(() => rig.Llm.Requests.Count == 2);
        rig.Llm.Hold.SetResult();
        await rig.Responder.WaitForAnswerAsync();

        Assert.EndsWith("Como você usaria injeção de dependência em uma API?", rig.Llm.Requests[1]);
        Assert.Equal("Resposta 2 do modelo pronta.", rig.Responder.Current.Answer);
        Assert.False(rig.Responder.Current.Stale);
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
        Assert.Equal("Resposta 1 do modelo pronta.", rig.Responder.Current.Answer);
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
    public async Task WithoutAQuestionNothingIsAnsweredAndTheWindowSaysWhatWasHeard()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Hoje a gente tem uma vaga aberta no time de pagamentos.");

        await rig.Asks(2);
        await rig.WaitsToConfirm();
        await rig.Responder.WaitForAnswerAsync();

        Assert.Empty(rig.Llm.Requests);
        Assert.Equal(AnswerState.Waiting, rig.Responder.Current.State);
        Assert.Equal("Hoje a gente tem uma vaga aberta no time de pagamentos.", rig.Responder.Current.Heard);
        Assert.Equal(string.Empty, rig.Responder.Current.Answer);
    }

    [Fact]
    public async Task WhatNobodyAskedDoesNotWipeTheAnswerOnScreen()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("O que é uma API REST?");
        rig.Transcriber.Texts.Enqueue("Foi a primeira vez que a gente falou disso.");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Asks(2);
        await rig.WaitsToConfirm();

        Assert.Single(rig.Llm.Requests);
        Assert.Equal("Resposta 1 do modelo pronta.", rig.Responder.Current.Answer);
        Assert.Equal(AnswerState.Ready, rig.Responder.Current.State);
    }

    [Fact]
    public async Task OnlyTheQuestionOfAMonologueGoesToTheModel()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue(
            "A gente usa microsserviços há alguns anos e cada time cuida do seu serviço. "
            + "Hoje temos um problema com filas. Como você lidaria com mensagens duplicadas?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        var request = Assert.Single(rig.Llm.Requests);
        Assert.EndsWith("Pergunta de agora: Como você lidaria com mensagens duplicadas?", request);
        Assert.DoesNotContain("microsserviços", request);
        Assert.Equal("Como você lidaria com mensagens duplicadas?", rig.Responder.Current.Question);

        // The transcript keeps everything that was said.
        Assert.Contains("microsserviços", Assert.Single(rig.Repository.Segments).Text);
    }

    [Fact]
    public async Task AQuestionWithoutAMarkWaitsForTheSilenceBeforeItIsAnswered()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Qual a diferença entre processo e thread.");

        await rig.Asks(2);
        await rig.Waits(0.5);

        Assert.Empty(rig.Llm.Requests);
        Assert.Equal("Qual a diferença entre processo e thread.", rig.Responder.Current.Question);

        await rig.Waits(0.6);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Single(rig.Llm.Requests);
        Assert.Equal("Resposta 1 do modelo pronta.", rig.Responder.Current.Answer);
    }

    [Fact]
    public async Task SpeechThatGoesOnDuringTheWaitStartsNoAnswerForThePartOfTheQuestion()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Qual a diferença entre processo e thread.");
        rig.Transcriber.Texts.Enqueue("e também corrotina.");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Asks(1);

        Assert.Empty(rig.Llm.Requests);

        await rig.WaitsToConfirm();
        await rig.Responder.WaitForAnswerAsync();

        var request = Assert.Single(rig.Llm.Requests);
        Assert.EndsWith("Pergunta de agora: Qual a diferença entre processo e thread. e também corrotina.", request);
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
        Assert.Contains("Resposta dada: Resposta 1 do modelo pronta.", rig.Llm.Requests[1]);
        Assert.EndsWith("Pergunta de agora: Em qual projeto foi isso?", rig.Llm.Requests[1]);
    }

    [Fact]
    public async Task AFollowUpInTheSameBreathGetsWhatWasSaidBeforeIt()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Vi que o serviço de pagamentos usa Kafka. E por quê?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        var request = Assert.Single(rig.Llm.Requests);
        Assert.Contains("Antes da pergunta, quem perguntou disse: Vi que o serviço de pagamentos usa Kafka.", request);
        Assert.EndsWith("Pergunta de agora: E por quê?", request);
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
        Assert.Contains("Migrei serviços", rig.Responder.Current.Basis);

        await rig.Speaks(1.5);
        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Contains("Pergunta: Você já usou Kubernetes?", rig.Llm.Requests[1]);
        Assert.Contains("Migrei serviços", rig.Llm.Requests[1]);
    }

    [Fact]
    public async Task ANewSubjectExplainsTheSubjectInsteadOfClaimingExperience()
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

        var request = rig.Llm.Requests[1];
        Assert.StartsWith("Pergunta de agora: Você tem experiência com React?", request);
        Assert.Contains("só o assunto", request);
        Assert.Contains("sem falar de mim", request);
        Assert.DoesNotContain("Kubernetes", request);
        Assert.StartsWith("Nada sobre isso no seu currículo.", rig.Responder.Current.Basis);
        Assert.EndsWith("conte um caso real seu com React.", rig.Responder.Current.Basis);
    }

    [Fact]
    public async Task WithoutAResumeAHistoryQuestionIsNotMadeUp()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Você tem experiência com mensageria?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Contains("só o assunto", Assert.Single(rig.Llm.Requests));
        Assert.StartsWith("Sem currículo para isso.", rig.Responder.Current.Basis);
        Assert.EndsWith("conte um caso real seu com mensageria.", rig.Responder.Current.Basis);
    }

    [Fact]
    public async Task AStoryOnlyTheParticipantCanTellIsNotWrittenByTheModel()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Conte uma situação em que você discordou do time?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Empty(rig.Llm.Requests);
        Assert.Equal(AnswerState.Ready, rig.Responder.Current.State);
        Assert.Equal(string.Empty, rig.Responder.Current.Answer);
        Assert.Contains("situação, tarefa, ação e resultado", rig.Responder.Current.Basis);

        await rig.Speaks(1.5);

        Assert.Empty(rig.Repository.Answers);
    }

    [Fact]
    public async Task AnAnswerThatClaimsExperienceNobodyWroteIsHeldBack()
    {
        var rig = new Rig();
        rig.Llm.Script = _ => ["Eu tenho experiência ", "com Kubernetes em produção há anos."];
        rig.Transcriber.Texts.Enqueue("Você já usou Kubernetes?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Speaks(1.5);

        Assert.Equal(string.Empty, rig.Responder.Current.Answer);
        Assert.EndsWith("conte um caso real seu com Kubernetes.", rig.Responder.Current.Basis);
        Assert.Empty(rig.Repository.Answers);
        Assert.Contains(rig.Logger.Entries, entry => entry.Message.StartsWith("Draft Held after", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFollowUpStillKnowsTheQuestionWhoseAnswerWasHeldBack()
    {
        var rig = new Rig();
        rig.Llm.Script = number => number == 1
            ? ["Eu tenho experiência ", "com Kafka em produção há anos."]
            : ["Escolheria o Kafka ", "pela retenção das mensagens."];
        rig.Transcriber.Texts.Enqueue("Você já usou Kafka?");
        rig.Transcriber.Texts.Enqueue("E por que você escolheria ele?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Speaks(1.5);
        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();
        await rig.Speaks(1.5);

        // "ele" is Kafka: the model gets the question, but never the text that was held back.
        var request = rig.Llm.Requests[1];
        Assert.Contains("Pergunta anterior", request);
        Assert.Contains("Você já usou Kafka?", request);
        Assert.DoesNotContain("tenho experiência", request);
        Assert.DoesNotContain("Resposta dada", request);
        Assert.Contains("Pergunta de agora: E por que você escolheria ele?", request);
        Assert.Equal("Escolheria o Kafka pela retenção das mensagens.", rig.Responder.Current.Answer);
        Assert.Equal("Escolheria o Kafka pela retenção das mensagens.", Assert.Single(rig.Repository.Answers).Text);
    }

    [Fact]
    public async Task AnAnswerThatCommentsOnTheQuestionIsHeldBack()
    {
        var rig = new Rig();
        rig.Llm.Script = _ => ["Eu não entendi bem a pergunta, ", "mas posso explicar o que é qualidade."];
        rig.Transcriber.Texts.Enqueue("Como você garante a qualidade do código?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal(string.Empty, rig.Responder.Current.Answer);
        Assert.Equal("Resposta descartada: comentava a pergunta em vez de responder.", rig.Responder.Current.Basis);
    }

    [Fact]
    public async Task WhatTheResumeSaysMayBeClaimedInFirstPerson()
    {
        var rig = new Rig(profile: Resume);
        rig.Llm.Script = _ => ["Trabalhei na Loja Exemplo ", "e migrei serviços para Kubernetes."];
        rig.Transcriber.Texts.Enqueue("Você já usou Kubernetes?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal("Trabalhei na Loja Exemplo e migrei serviços para Kubernetes.", rig.Responder.Current.Answer);
    }

    [Fact]
    public async Task EachPieceIsTranscribedKnowingWhatTheQuestionAlreadySaid()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Como você usaria injeção de dependência");
        rig.Transcriber.Texts.Enqueue("em uma API?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Asks(1);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        Assert.Equal([string.Empty, "Como você usaria injeção de dependência"], rig.Transcriber.Previous);
    }

    [Theory]
    [InlineData("[Música]")]
    [InlineData("C, C, C, C")]
    public async Task SoundAnnotationsAndLoopsNeverBecomeTheQuestion(string garbage)
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue(garbage);

        await rig.Asks(2);
        await rig.WaitsToConfirm();

        Assert.Empty(rig.Repository.Segments);
        Assert.Empty(rig.Llm.Requests);
        Assert.Equal(string.Empty, rig.Responder.Current.Heard);
    }

    [Fact]
    public async Task TheParticipantCanAskForAnAnswerToWhatWasHeard()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Hoje a gente tem uma vaga aberta no time de pagamentos.");

        await rig.Asks(2);
        await rig.WaitsToConfirm();
        Assert.Empty(rig.Llm.Requests);

        rig.Responder.AnswerNow();
        await rig.Waits(0.1);
        await rig.Responder.WaitForAnswerAsync();

        var request = Assert.Single(rig.Llm.Requests);
        Assert.EndsWith("Pergunta de agora: Hoje a gente tem uma vaga aberta no time de pagamentos.", request);
        Assert.Equal("Resposta 1 do modelo pronta.", rig.Responder.Current.Answer);
    }

    [Fact]
    public async Task TheLogsSayWhatWasDecidedWithoutSayingWhatWasAsked()
    {
        var rig = new Rig();
        rig.Transcriber.Texts.Enqueue("Qual é a diferença entre processo e thread?");

        await rig.Asks(2);
        await rig.Waits(0.5);
        await rig.Responder.WaitForAnswerAsync();

        var messages = rig.Logger.Entries.Select(entry => entry.Message).ToList();
        Assert.Contains(messages, message => message.StartsWith("Question gate: Answer (8 words heard, 8 in the question, Mark)", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.StartsWith("Draft Completed after", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.Contains("thread", StringComparison.OrdinalIgnoreCase));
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
