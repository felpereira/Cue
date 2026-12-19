using Cue.Application;
using Cue.Application.Ports;

namespace Cue.Tests.Application;

public class AnswerPlannerTests
{
    private static readonly PersonalProfile WithResume = new(string.Empty, "Loja Exemplo - Desenvolvedor (2022)\n- Migrei serviços para Kubernetes.");

    private static AnswerPlan Plan(string question, PersonalProfile? profile = null, AnswerMaterial? material = null) =>
        AnswerPlanner.Plan(profile, question, material ?? AnswerMaterial.Nothing);

    [Fact]
    public void AReadyAnswerIsShownAsWrittenWithoutTheModel()
    {
        var plan = Plan("Qual é a sua pretensão?", WithResume, new AnswerMaterial(MaterialKind.ReadyAnswer, "Busco a faixa do mercado."));

        Assert.Equal(AnswerSource.Ready, plan.Source);
        Assert.Equal("Busco a faixa do mercado.", plan.Text);
        Assert.Contains("Resposta pronta", plan.Basis);
    }

    [Fact]
    public void TheLinesOfTheResumeGoToTheModelAndAreShown()
    {
        var plan = Plan("Você já usou Kubernetes?", WithResume, new AnswerMaterial(MaterialKind.Resume, "Loja Exemplo\n- Migrei serviços."));

        Assert.Equal(AnswerSource.Model, plan.Source);
        Assert.Equal(AnswerStyle.Resume, plan.Style);
        Assert.Equal("Do seu currículo:\nLoja Exemplo\n- Migrei serviços.", plan.Basis);
    }

    [Theory]
    [InlineData("Você já usou Kubernetes em produção?", "Kubernetes")]
    [InlineData("Qual a sua experiência com mensageria?", "mensageria")]
    [InlineData("Você tem experiência com React e Redux?", "React e Redux")]
    public void WithoutAResumeAHistoryQuestionExplainsTheSubjectAndHintsAtARealCase(string question, string subject)
    {
        var plan = Plan(question);

        Assert.Equal(AnswerSource.Model, plan.Source);
        Assert.Equal(AnswerStyle.Concept, plan.Style);
        Assert.StartsWith("Sem currículo para isso.", plan.Basis);
        Assert.EndsWith($"conte um caso real seu com {subject}.", plan.Basis);
    }

    [Fact]
    public void ASubjectOnlyListedInTheResumeSaysSo()
    {
        var plan = Plan("Você já usou Redis?", WithResume, new AnswerMaterial(MaterialKind.SkillList, "Redis"));

        Assert.Equal(AnswerStyle.Concept, plan.Style);
        Assert.Contains("só aparece em lista (Redis)", plan.Basis);
        Assert.EndsWith("conte um caso real seu com Redis.", plan.Basis);
    }

    [Fact]
    public void ASubjectMissingFromTheResumeSaysTheResumeHasNothing()
    {
        var plan = Plan("Você tem experiência com React?", WithResume);

        Assert.Equal(AnswerStyle.Concept, plan.Style);
        Assert.StartsWith("Nada sobre isso no seu currículo.", plan.Basis);
    }

    [Theory]
    [InlineData("Conte uma situação em que você discordou do time.", "situação, tarefa, ação e resultado")]
    [InlineData("Quais são os seus pontos fortes?", "Respostas prontas")]
    [InlineData("Me fale sobre você.", "quem você é hoje")]
    [InlineData("Você já trabalhou com isso?", "Conte um caso real seu.")]
    public void AQuestionOnlyTheParticipantCanAnswerDoesNotCallTheModel(string question, string hint)
    {
        var plan = Plan(question);

        Assert.Equal(AnswerSource.Hint, plan.Source);
        Assert.Equal(string.Empty, plan.Text);
        Assert.Contains(hint, plan.Basis);
    }

    [Theory]
    [InlineData("Qual a diferença entre processo e thread?")]
    [InlineData("Como você garante a qualidade do código?")]
    [InlineData("Como você abordaria um bug em produção?")]
    [InlineData("O que você acha de microsserviços?")]
    public void AnApproachOrAConceptIsAnsweredByTheModelInFirstPerson(string question)
    {
        var plan = Plan(question);

        Assert.Equal(AnswerSource.Model, plan.Source);
        Assert.Equal(AnswerStyle.Generic, plan.Style);
        Assert.Equal(string.Empty, plan.Basis);
    }

    [Fact]
    public void AGenericQuestionTellsWhenTheResumeHasNothingAboutIt()
    {
        var plan = Plan("Como você abordaria uma migração de banco?", WithResume);

        Assert.Equal("Nada sobre isso no seu currículo.", plan.Basis);
    }

    [Fact]
    public void AConceptQuestionDoesNotMentionTheResume()
    {
        var plan = Plan("O que é uma API REST?", WithResume);

        Assert.Equal(string.Empty, plan.Basis);
    }
}
