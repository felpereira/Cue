using Cue.Application;

namespace Cue.Tests.Application;

public class AnswerGuardTests
{
    [Theory]
    [InlineData("Eu tenho experiência com Kubernetes em produção.")]
    [InlineData("Tenho bastante experiência com mensageria.")]
    [InlineData("Não tenho experiência com isso.")]
    [InlineData("Já usei Kafka em um projeto de pagamentos.")]
    [InlineData("Eu trabalhei com AWS: EC2, S3 e Lambda.")]
    [InlineData("Hoje trabalho na Microsoft com nuvem.")]
    [InlineData("Tenho 8 anos de experiência com .NET.")]
    [InlineData("No meu último projeto migramos tudo para Kubernetes.")]
    [InlineData("Sou desenvolvedor há bastante tempo.")]
    [InlineData("Sou formado em Ciência da Computação.")]
    [InlineData("Na minha empresa isso é feito com filas.")]
    [InlineData("Escolho essa tecnologia porque eu já domino ela.")]
    [InlineData("Escolho as tecnologias que domino melhor.")]
    [InlineData("Minha experiência com Scrum me ensinou a importância de prazos realistas.")]
    [InlineData("Na minha experiência em filas, a idempotência é o que mais importa.")]
    public void ClaimingExperienceThatNoFileSaysIsBlocked(string answer)
    {
        Assert.Equal(Violation.Experience, AnswerGuard.Check(answer, AnswerStyle.Generic));
        Assert.Equal(Violation.Experience, AnswerGuard.Check(answer, AnswerStyle.Concept));
    }

    [Theory]
    [InlineData("Eu não entendi bem a pergunta, mas posso explicar.")]
    [InlineData("Eu não sei nada sobre o seu passado, então vou explicar o conceito.")]
    [InlineData("A pergunta é sobre mensageria.")]
    [InlineData("Pelo que está na transcrição, você quer saber de filas.")]
    [InlineData("Como assistente, não posso falar da sua experiência.")]
    [InlineData("Isso não consta no seu currículo.")]
    public void TalkingAboutTheQuestionIsBlockedInEveryStyle(string answer)
    {
        Assert.Equal(Violation.Meta, AnswerGuard.Check(answer, AnswerStyle.Generic));
        Assert.Equal(Violation.Meta, AnswerGuard.Check(answer, AnswerStyle.Concept));
        Assert.Equal(Violation.Meta, AnswerGuard.Check(answer, AnswerStyle.Resume));
    }

    [Theory]
    [InlineData("Kubernetes é uma plataforma que orquestra contêineres, cuidando de deploy, escala e recuperação de falhas.")]
    [InlineData("O trabalho em equipe depende de comunicação clara e de acordos simples.")]
    [InlineData("Um índice acelera a leitura, mas deixa a escrita um pouco mais lenta.")]
    [InlineData("Mensageria desacopla quem envia de quem recebe, e a fila absorve os picos de carga.")]
    public void AnExplanationWithoutClaimsPassesInEveryStyle(string answer)
    {
        Assert.Equal(Violation.None, AnswerGuard.Check(answer, AnswerStyle.Generic));
        Assert.Equal(Violation.None, AnswerGuard.Check(answer, AnswerStyle.Concept));
    }

    [Theory]
    [InlineData("Eu garanto a qualidade com testes automatizados, revisão de código e monitoramento em produção.")]
    [InlineData("Eu usaria uma fila para desacoplar os serviços e absorver picos de carga.")]
    [InlineData("Escolho a ferramenta pelo problema, não pela moda, e começo pela mais simples.")]
    public void AnApproachInFirstPersonIsFineWhenItClaimsNoPast(string answer)
    {
        Assert.Equal(Violation.None, AnswerGuard.Check(answer, AnswerStyle.Generic));
    }

    [Theory]
    [InlineData("Eu uso Kubernetes para orquestrar contêineres.")]
    [InlineData("Eu cuido do deploy com ele.")]
    public void ExplainingTheSubjectDoesNotSpeakAsTheParticipant(string answer)
    {
        Assert.Equal(Violation.Experience, AnswerGuard.Check(answer, AnswerStyle.Concept));
        Assert.Equal(Violation.None, AnswerGuard.Check(answer, AnswerStyle.Generic));
    }

    [Fact]
    public void TheLinesOfTheResumeMayBeRepeatedAsClaims()
    {
        const string answer = "Trabalhei na Loja Exemplo por dois anos e liderei a migração de 12 serviços. Tenho 8 anos de experiência.";

        Assert.Equal(Violation.None, AnswerGuard.Check(answer, AnswerStyle.Resume));
        Assert.Equal(Violation.Experience, AnswerGuard.Check(answer, AnswerStyle.Generic));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("Kubernetes é", 0)]
    [InlineData("Kubernetes é uma plataforma", 27)]
    [InlineData("Kubernetes é uma plataforma. Ela", 28)]
    [InlineData("Primeira frase. Segunda frase com mais palavras", 47)]
    [InlineData("Primeira frase. Seg", 15)]
    [InlineData("Usei o node.js e o .NET", 23)]
    [InlineData("Usei", 0)]
    public void ASentenceIsShownOnlyWhenItIsCompleteOrHasEnoughWordsToBeChecked(string text, int released)
    {
        Assert.Equal(released, AnswerGuard.Releasable(text));
    }
}
