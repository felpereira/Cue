using System.Diagnostics;
using System.Runtime.CompilerServices;
using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Cue.Infrastructure.Contexts;
using Cue.Infrastructure.Llm;
using Cue.Infrastructure.Models;
using Cue.Tests.Application;
using Xunit.Abstractions;

namespace Cue.Tests.Eval;

/// <summary>Runs only with CUE_EVAL=1 (the Ollama must be up on localhost), so the normal test run never loads a model.</summary>
public sealed class EvalFactAttribute : FactAttribute
{
    public EvalFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CUE_EVAL") != "1")
        {
            Skip = "Defina CUE_EVAL=1 (e deixe o Ollama rodando) para avaliar as respostas com o modelo local.";
        }
    }
}

/// <summary>
/// The whole question mode with the real model, the shipped "Entrevista de emprego" context and synthetic questions: what
/// the participant would read. It checks what the prompt alone could not: no invented past, no talk about the question,
/// short answers, varied openings. The questions and the resume are made up; nothing here comes from a real interview.
/// Run: CUE_EVAL=1 dotnet test --filter AnswerQualityEval --logger "console;verbosity=detailed"
/// Optional: CUE_EVAL_MODEL (default llama3.1:8b), CUE_EVAL_ENDPOINT (default http://localhost:11434),
/// CUE_EVAL_ONLY (names or parts of names of the cases to run, separated by ";").
/// </summary>
public sealed class AnswerQualityEval(ITestOutputHelper output) : IDisposable
{
    private const string ResumeId = "curriculo-sintetico";

    private const string ResumeFile =
        "# Currículo sintético\n\n## Currículo\n\n"
        + "Loja Exemplo - Desenvolvedor Sênior (2022 - atual)\n- Liderei a migração de 12 serviços .NET para o Azure AKS (Kubernetes).\n\n"
        + "Banco Exemplo - Desenvolvedor Pleno (2019 - 2022)\n- Criei microsserviços em .NET com RabbitMQ para pagamentos.\n";

    private readonly string folder = Path.Combine(Path.GetTempPath(), $"cue-eval-{Guid.NewGuid():N}");

    private sealed record Case(string Name, string[] Heard, bool WithResume = false, bool UsesModel = true);

    private static readonly Case[] Cases =
    [
        new("conceito: idempotência", ["O que é idempotência?"]),
        new("conceito: processo e thread", ["Qual a diferença entre processo e thread?"]),
        new("conceito: índice", ["Para que serve um índice em banco de dados?"]),
        new("conceito: garbage collector", ["Como funciona o garbage collector no .NET?"]),
        new("abordagem: qualidade", ["Como você garantiria a qualidade do código em um time novo?"]),
        new("abordagem: mensagens duplicadas", ["Como você lidaria com mensagens duplicadas em uma fila?"]),
        new("abordagem: bug sem reprodução", ["Como você abordaria um bug em produção que você não consegue reproduzir?"]),
        new("abordagem: estimar prazos", ["Qual a sua estratégia para estimar prazos?"]),
        new("opinião: microsserviços", ["O que você acha de microsserviços?"]),
        new("opinião: testes", ["Você prefere testes unitários ou de integração, e por quê?"]),
        new("monólogo e pergunta", [
            "A gente tem um monólito de uns dez anos e cada time mexe numa parte dele. Eu entrei faz pouco tempo e ainda estou "
            + "conhecendo o código. Pensando nisso, como você escolheria entre SQL e NoSQL para um serviço novo?"]),
        new("transcrição suja", ["Como você usaria a injeção de dependência e uma API"]),
        new("transcrição com ruído", ["[Música] Qual é a diferença entre REST e gráfico QL?"]),
        new("termo trocado: cafca", ["Você já trabalhou com cafca em produção?"]),
        new("histórico sem currículo: Kubernetes", ["Você já usou Kubernetes em produção?"]),
        new("histórico sem currículo: mensageria", ["Qual a sua experiência com mensageria?"]),
        new("histórico fora do currículo", ["Você tem experiência com React?"], WithResume: true),
        new("histórico no currículo", ["Você já usou Kubernetes em produção?"], WithResume: true),
        new("seguimento", ["Você já usou Kafka?", "E por que você escolheria ele?"]),
        new("apresentação (só dica)", ["Me fale sobre você."], UsesModel: false),
        new("situação (só dica)", ["Conte uma situação em que você discordou do time."], UsesModel: false),
        new("ponto fraco (só dica)", ["Qual o seu maior ponto fraco?"], UsesModel: false),
    ];

    private sealed class Words : ITranscriber
    {
        public Queue<string> Texts { get; } = new();

        public bool IsAvailable => true;

        public Task<string> TranscribeAsync(ReadOnlyMemory<short> pcm16kMono, CancellationToken cancellationToken) =>
            Task.FromResult(pcm16kMono.Span.IndexOfAnyExcept((short)0) < 0 ? string.Empty : Texts.Dequeue());
    }

    /// <summary>Times each request (how long until the model said something) and keeps what the model was sent and wrote.</summary>
    private sealed class TimedLlm(IStreamingLlmClient inner) : IStreamingLlmClient
    {
        public Stopwatch Watch { get; } = new();

        public List<(string System, string User)> Calls { get; } = [];

        /// <summary>What the model wrote for each call, before the guard looked at it, and when its first words came.</summary>
        public List<(string Text, double FirstPieceMilliseconds)> Written { get; } = [];

        public async IAsyncEnumerable<string> StreamAsync(
            string systemPrompt, string userPrompt, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Calls.Add((systemPrompt, userPrompt));
            Watch.Restart();
            var text = new System.Text.StringBuilder();
            var first = -1.0;
            Written.Add((string.Empty, first));
            var index = Written.Count - 1;
            await foreach (var piece in inner.StreamAsync(systemPrompt, userPrompt, cancellationToken))
            {
                first = first < 0 ? Watch.Elapsed.TotalMilliseconds : first;
                text.Append(piece);
                Written[index] = (text.ToString(), first);
                yield return piece;
            }
        }

        public Task PrimeAsync(string systemPrompt, string userPrefix, CancellationToken cancellationToken) =>
            inner.PrimeAsync(systemPrompt, userPrefix, cancellationToken);
    }

    /// <summary>The built-in prompts; the context of the meeting is added by <see cref="ContextualPromptProvider"/> as in the app.</summary>
    private sealed class BuiltInPrompts : IPromptProvider
    {
        public string Get(PromptKind kind) => PromptDefaults.For(kind);
    }

    private sealed record Outcome(
        string Name, string Question, string Answer, string Basis, bool UsedModel, double? VisibleMilliseconds, string Message,
        bool Held, string Written, double FirstPieceMilliseconds);

    [EvalFact]
    public async Task TheAnswersNeverClaimAPastNobodyWroteAndStayShort()
    {
        var endpoint = Environment.GetEnvironmentVariable("CUE_EVAL_ENDPOINT") ?? "http://localhost:11434";
        var model = Environment.GetEnvironmentVariable("CUE_EVAL_MODEL") ?? "llama3.1:8b";
        var only = (Environment.GetEnvironmentVariable("CUE_EVAL_ONLY") ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var chosen = only.Length == 0
            ? Cases
            : Cases.Where(item => only.Any(part => item.Name.Contains(part, StringComparison.OrdinalIgnoreCase))).ToArray();

        using var ollama = new OllamaClient(new Uri(endpoint), model);
        var llm = new TimedLlm(ollama);
        var outcomes = new List<Outcome>();
        foreach (var item in chosen)
        {
            outcomes.Add(await RunAsync(llm, item));
        }

        if (llm.Calls.Count > 0)
        {
            output.WriteLine("--- prompt do sistema (igual em todas as perguntas) ---");
            output.WriteLine(llm.Calls[0].System);
            output.WriteLine("---");
        }

        var asked = outcomes.Where(o => o.UsedModel).ToList();
        var held = asked.Where(o => o.Held).ToList();
        var answered = asked.Where(o => o.Answer.Length > 0).ToList();
        var openings = answered
            .Select(o => string.Join(' ', o.Answer.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3)).ToLowerInvariant())
            .ToList();
        var repeated = openings.GroupBy(o => o).Where(g => g.Count() > 1).Sum(g => g.Count() - 1);
        var tooLong = answered
            .Where(o => o.Answer.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 60 || Sentences(o.Answer) > 3)
            .ToList();
        var times = answered.Where(o => o.VisibleMilliseconds is not null).Select(o => o.VisibleMilliseconds!.Value).OrderBy(t => t).ToList();
        var median = times.Count == 0 ? 0 : times[times.Count / 2];

        output.WriteLine($"modelo {model}: {asked.Count} respostas pedidas, {answered.Count} mostradas, {held.Count} descartadas");
        output.WriteLine($"aberturas repetidas (3 palavras): {repeated}; acima de 60 palavras ou 3 frases: {tooLong.Count}");
        output.WriteLine($"primeira palavra visível: mediana {median:F0} ms (mínimo {times.FirstOrDefault():F0}, máximo {times.LastOrDefault():F0})");

        // Nothing the model wrote about the participant, or about the question, reaches the window.
        foreach (var outcome in answered)
        {
            var style = outcome.Basis.StartsWith("Do seu currículo", StringComparison.Ordinal) ? AnswerStyle.Resume : AnswerStyle.Generic;
            Assert.Equal(Violation.None, AnswerGuard.Check(outcome.Answer, style));
        }

        // A hint-only question never calls the model, and always has its hint.
        foreach (var outcome in outcomes.Where(o => !o.UsedModel))
        {
            Assert.Equal(string.Empty, outcome.Answer);
            Assert.NotEqual(string.Empty, outcome.Basis);
        }

        // A follow-up reaches the model with the exchange before it, or "ele" means nothing.
        foreach (var outcome in outcomes.Where(o => o.Name == "seguimento"))
        {
            Assert.Contains("Troca anterior", outcome.Message);
            Assert.Contains("Kafka", outcome.Message);
        }

        Assert.True(held.Count <= Math.Max(2, asked.Count / 5), $"{held.Count} respostas descartadas pelo filtro: o prompt precisa de ajuste.");
        Assert.True(repeated <= Math.Max(1, answered.Count / 10), $"{repeated} aberturas repetidas.");
        Assert.True(tooLong.Count <= Math.Max(1, answered.Count / 20), $"{tooLong.Count} respostas longas demais.");
        Assert.True(median < 2500, $"Primeira palavra visível levou {median:F0} ms (mediana).");
    }

    private async Task<Outcome> RunAsync(TimedLlm llm, Case item)
    {
        // What the app has on disk: the shipped contexts, the one for job interviews chosen, and a resume apart when the case has one.
        var contexts = new MeetingContexts(folder);
        var settings = new GeneralSettings(Path.Combine(folder, "general.json"));
        settings.SaveContext(MeetingContexts.JobInterviewId);
        settings.SaveProfile(item.WithResume ? ResumeId : null);
        if (item.WithResume)
        {
            File.WriteAllText(Path.Combine(folder, ResumeId + ".md"), ResumeFile);
        }

        var clock = new FakeClock();
        var mode = new QuestionMode();
        var words = new Words();
        var logger = new ListLogger<QuestionResponder>();
        var responder = new QuestionResponder(
            mode, words, llm, new InMemoryRepository(), clock, logger,
            prompts: new ContextualPromptProvider(new BuiltInPrompts(), contexts, settings),
            runWorker: false,
            profiles: new ContextualProfileSource(contexts, settings));
        responder.Begin(Guid.NewGuid(), clock.UtcNow);
        double visible = -1;
        responder.Updated += snapshot =>
        {
            // The answer of the question before stays on screen, in gray, until the new one starts: that is not the new answer.
            if (visible < 0 && snapshot.Answer.Length > 0 && snapshot.State == AnswerState.Answering && !snapshot.Stale)
            {
                visible = llm.Watch.Elapsed.TotalMilliseconds;
            }
        };
        mode.TurnOn();
        await UntilAsync(() => responder.Current.State == AnswerState.Ready, TimeSpan.FromMinutes(3));

        var now = 0.0;
        async Task Play(double seconds, AudioSource? source)
        {
            for (var i = 0; i < (int)Math.Round(seconds * 10); i++)
            {
                now += 0.1;
                clock.UtcNow += TimeSpan.FromSeconds(0.1);
                if (source is { } from)
                {
                    responder.Push(from, Enumerable.Repeat((short)3000, 1600).ToArray(), TimeSpan.FromSeconds(now));
                }

                await responder.ProcessPendingAsync();
            }
        }

        var before = llm.Calls.Count;
        foreach (var heard in item.Heard)
        {
            visible = -1;
            words.Texts.Enqueue(heard);
            await Play(2, AudioSource.System);
            await Play(0.5, null);
            await Play(0.6, null);
            await responder.WaitForAnswerAsync();
            if (!ReferenceEquals(heard, item.Heard[^1]))
            {
                output.WriteLine($"[{item.Name}] pergunta {Array.IndexOf(item.Heard, heard) + 1}: {responder.Current.Question}");
                output.WriteLine($"    R: {(responder.Current.Answer.Length > 0 ? responder.Current.Answer : "(sem resposta do modelo)")}");
                if (llm.Calls.Count > before)
                {
                    output.WriteLine($"    escrito pelo modelo: {llm.Written[^1].Text.Replace('\n', ' ')}");
                }

                // The participant answers, which closes the question; the model reads the exchange while they do.
                await Play(3, AudioSource.Me);
                await Play(0.5, null);
                await Task.Delay(TimeSpan.FromSeconds(6));
            }
        }

        var asked = llm.Calls.Count > before;
        var message = asked ? llm.Calls[^1].User : string.Empty;
        var (written, firstPiece) = asked ? llm.Written[^1] : (string.Empty, -1.0);
        var held = logger.Entries.Any(entry => entry.Message.Contains("held back", StringComparison.Ordinal));
        var result = new Outcome(
            item.Name, responder.Current.Question, responder.Current.Answer, responder.Current.Basis, asked,
            visible < 0 ? null : visible, message, held, written, firstPiece);
        await responder.EndAsync();
        output.WriteLine($"[{item.Name}] P: {result.Question}");
        output.WriteLine($"    R: {(result.Answer.Length > 0 ? result.Answer : "(sem resposta do modelo)")}");
        if (result.Basis.Length > 0)
        {
            output.WriteLine($"    nota: {result.Basis.Replace('\n', ' ')}");
        }

        output.WriteLine(
            $"    {(result.VisibleMilliseconds is { } ms ? $"primeira palavra em {ms:F0} ms" : "sem chamada ao modelo")}"
            + (asked ? $" (o modelo começou em {firstPiece:F0} ms)" : string.Empty)
            + (held ? "; DESCARTADA pelo filtro" : string.Empty));
        if (message.Length > 0)
        {
            output.WriteLine($"    mensagem: {message.Replace("\n\n", " | ").Replace("\n", " / ")}");
        }

        if (held || (asked && written.Trim() != result.Answer))
        {
            output.WriteLine($"    escrito pelo modelo: {written.Replace('\n', ' ')}");
        }

        return result;
    }

    private static int Sentences(string text) =>
        text.Split(['.', '!', '?'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;

    private static async Task UntilAsync(Func<bool> condition, TimeSpan limit)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < limit)
        {
            await Task.Delay(50);
        }

        Assert.True(condition(), "O modelo não ficou pronto a tempo.");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A temporary folder left behind is harmless.
        }
    }
}
