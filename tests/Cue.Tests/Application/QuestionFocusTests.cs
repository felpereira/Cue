using Cue.Application;

namespace Cue.Tests.Application;

public class QuestionFocusTests
{
    private static int Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    [Fact]
    public void TheQuestionAtTheEndOfAMonologueIsTheOnlyThingAnswered()
    {
        var focus = QuestionFocus.Find(
            "A gente usa microsserviços há alguns anos e cada time cuida do seu serviço. "
            + "Hoje temos um problema com filas que reprocessam mensagens. Como você lidaria com mensagens duplicadas?");

        Assert.True(focus.HasQuestion);
        Assert.Equal(QuestionSignal.Mark, focus.Signal);
        Assert.True(focus.EndsWithMark);
        Assert.Equal("Como você lidaria com mensagens duplicadas?", focus.Question);
        Assert.StartsWith("A gente usa microsserviços", focus.Before);
        Assert.EndsWith("reprocessam mensagens.", focus.Before);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Obrigado por vir. Hoje a gente tem uma vaga aberta para o time de pagamentos. O processo tem três etapas.")]
    [InlineData("Eu entrei na empresa em 2019 e desde então a gente cresceu bastante, principalmente na área de dados.")]
    [InlineData("Como eu disse antes, a gente usa Kafka para quase tudo que precisa de fila aqui dentro da empresa hoje.")]
    public void WithoutAQuestionThereIsNothingToAnswer(string heard)
    {
        var focus = QuestionFocus.Find(heard);

        Assert.False(focus.HasQuestion);
        Assert.Equal(string.Empty, focus.Question);
    }

    [Theory]
    [InlineData("[Música]")]
    [InlineData("C, C, C, C?")]
    [InlineData("Hã?")]
    [InlineData("Certo?")]
    [InlineData("Ah, é?")]
    public void NoiseAndSingleWordsAreNotQuestions(string heard)
    {
        Assert.False(QuestionFocus.Find(heard).HasQuestion);
    }

    [Theory]
    [InlineData("Tudo bem com você?")]
    [InlineData("Bom dia, tudo bem?")]
    [InlineData("Você consegue me ouvir?")]
    [InlineData("Está me ouvindo bem?")]
    [InlineData("Podemos começar?")]
    [InlineData("Faz sentido pra você?")]
    [InlineData("Ficou claro?")]
    public void CheckingTheCallIsNotAQuestionForTheAnswer(string heard)
    {
        Assert.False(QuestionFocus.Find(heard).HasQuestion);
    }

    [Fact]
    public void ASentenceThatAsksAboutTheSubjectIsStillAQuestionWhenItMentionsMakingSense()
    {
        Assert.True(QuestionFocus.Find("Faz sentido usar Kafka nesse cenário de pagamentos?").HasQuestion);
    }

    [Theory]
    [InlineData("Qual a diferença entre processo e thread.", QuestionSignal.Opening)]
    [InlineData("Como funciona o garbage collector no .NET.", QuestionSignal.Opening)]
    [InlineData("Por que você escolheria uma fila em vez de uma chamada direta.", QuestionSignal.Direct)]
    [InlineData("Então, como você faria o deploy dessa aplicação sem derrubar o serviço.", QuestionSignal.Direct)]
    [InlineData("Por que usar uma fila em vez de uma chamada direta.", QuestionSignal.Opening)]
    [InlineData("Me fala um pouco sobre a sua experiência com cloud.", QuestionSignal.Request)]
    [InlineData("Explique como funciona um índice em banco de dados.", QuestionSignal.Request)]
    [InlineData("Eu queria entender como você organiza os testes de um projeto novo.", QuestionSignal.Request)]
    [InlineData("Você já trabalhou com Kafka.", QuestionSignal.Direct)]
    [InlineData("Já usou o RabbitMQ em produção.", QuestionSignal.Direct)]
    [InlineData("Você usaria cache nesse caso.", QuestionSignal.Direct)]
    [InlineData("Pode explicar como funciona o garbage collector?", QuestionSignal.Mark)]
    [InlineData("Entendi o seu ponto, qual seria a alternativa", QuestionSignal.Opening)]
    public void TheFastTranscriptionOftenEndsAQuestionWithAPeriod(string heard, QuestionSignal signal)
    {
        var focus = QuestionFocus.Find(heard);

        Assert.True(focus.HasQuestion);
        Assert.Equal(signal, focus.Signal);
        Assert.False(focus.EndsWithMark && signal != QuestionSignal.Mark);
    }

    [Fact]
    public void AShortFollowUpIsAQuestion()
    {
        var focus = QuestionFocus.Find("E por quê?");

        Assert.True(focus.HasQuestion);
        Assert.Equal("E por quê?", focus.Question);
    }

    [Fact]
    public void ABeforeSentenceGivesTheFollowUpItsSubject()
    {
        var focus = QuestionFocus.Find("Vi que o serviço de pagamentos usa Kafka. E por quê?");

        Assert.Equal("E por quê?", focus.Question);
        Assert.Equal("Vi que o serviço de pagamentos usa Kafka.", focus.Before);
    }

    [Fact]
    public void QuestionsInARowAreOneQuestion()
    {
        var focus = QuestionFocus.Find("Como você usaria Kafka? Em que cenários? Com muita carga?");

        Assert.Equal("Como você usaria Kafka? Em que cenários? Com muita carga?", focus.Question);
        Assert.Equal(string.Empty, focus.Before);
    }

    [Fact]
    public void AShortFragmentBetweenQuestionsBelongsToThem()
    {
        var focus = QuestionFocus.Find("Como você usaria Kafka? Em um cenário de pagamentos. Com alta carga?");

        Assert.Equal("Como você usaria Kafka? Em um cenário de pagamentos. Com alta carga?", focus.Question);
    }

    [Fact]
    public void TheLaterQuestionReplacesTheEarlierOne()
    {
        var focus = QuestionFocus.Find("Como você usa Kafka? Certo. Agora vamos mudar de assunto e falar de bancos de dados. Qual a diferença entre SQL e NoSQL?");

        Assert.Equal("Qual a diferença entre SQL e NoSQL?", focus.Question);
        Assert.Contains("Como você usa Kafka?", focus.Before);
    }

    [Fact]
    public void WhatTheSpeakerAddsAfterTheQuestionGoesWithIt()
    {
        var focus = QuestionFocus.Find("Como você garante a idempotência de uma API de pagamentos? Pode ser um exemplo simples.");

        Assert.Equal("Como você garante a idempotência de uma API de pagamentos? Pode ser um exemplo simples.", focus.Question);
        Assert.False(focus.EndsWithMark);
    }

    [Fact]
    public void AQuestionIsCutAtSixtyWordsKeepingWhatAsks()
    {
        var explanation = string.Join(' ', Enumerable.Repeat("a gente tem muitos serviços antigos aqui", 20)) + ".";
        var focus = QuestionFocus.Find("Como você migraria um monólito para serviços menores? " + explanation);

        Assert.Equal(QuestionFocus.MaxQuestionWords, Words(focus.Question));
        Assert.StartsWith("Como você migraria um monólito", focus.Question);
    }

    [Fact]
    public void ALongQuestionKeepsItsLastSixtyWords()
    {
        var focus = QuestionFocus.Find(string.Join(' ', Enumerable.Range(1, 90).Select(i => $"termo{i}")) + " como você faria isso?");

        Assert.Equal(QuestionFocus.MaxQuestionWords, Words(focus.Question));
        Assert.EndsWith("como você faria isso?", focus.Question);
        Assert.StartsWith("termo35 ", focus.Question);
    }

    [Theory]
    [InlineData("A gente usa Kafka aqui, né?", false)]
    [InlineData("Isso é bem comum nos times de dados, sabe?", false)]
    [InlineData("Você já usou Kafka, né?", true)]
    [InlineData("Qual a diferença entre processo e thread, certo?", true)]
    public void AQuestionTagAsksForAgreementNotForAnAnswer(string heard, bool isQuestion)
    {
        Assert.Equal(isQuestion, QuestionFocus.Find(heard).HasQuestion);
    }

    [Fact]
    public void ALowerCaseWordAfterAPeriodIsTheSameSentence()
    {
        var focus = QuestionFocus.Find("Como você usaria injeção de dependência. em uma API?");

        Assert.Equal("Como você usaria injeção de dependência. em uma API?", focus.Question);
        Assert.Equal(string.Empty, focus.Before);
    }

    [Fact]
    public void ANameWithADotDoesNotEndTheSentence()
    {
        var focus = QuestionFocus.Find("Obrigado. Você já usou node.js ou .NET em produção?");

        Assert.Equal("Você já usou node.js ou .NET em produção?", focus.Question);
    }

    [Fact]
    public void ASentenceThatOnlyEndsWithAPeriodAndTalksAboutItselfIsNotAskingForTheHistory()
    {
        Assert.False(QuestionFocus.Find("Eu li o seu currículo ontem.").HasQuestion);
    }

    [Fact]
    public void TheTailOfWhatWasHeardStartsAtASentenceWhenItFits()
    {
        var heard = "Primeiro vamos falar do time. " + string.Join(' ', Enumerable.Repeat("palavra", 30)) + ". "
            + "Depois me conta sobre os seus projetos mais recentes.";

        var tail = QuestionFocus.Tail(heard);

        Assert.True(Words(tail) <= QuestionFocus.ForcedWords);
        Assert.EndsWith("Depois me conta sobre os seus projetos mais recentes.", tail);
        Assert.DoesNotContain("Primeiro", tail);
    }

    [Fact]
    public void TheTailOfASingleLongSentenceKeepsItsEnd()
    {
        var tail = QuestionFocus.Tail(string.Join(' ', Enumerable.Range(1, 100).Select(i => $"w{i}")));

        Assert.Equal(QuestionFocus.ForcedWords, Words(tail));
        Assert.EndsWith("w100", tail);
    }
}
