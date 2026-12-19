using Cue.Application;
using Cue.Application.Ports;

namespace Cue.Tests.Application;

public class ProfileMatcherTests
{
    private const string Ready = """
        - fale sobre você, se apresente: Sou desenvolvedor e gosto de resolver problemas.
        - pretensão salarial, salário: Busco uma faixa compatível com o mercado.
        - ponto fraco, defeito: Às vezes demoro a delegar,
          e venho melhorando isso.
        """;

    private const string Resume = """
        Pessoa Exemplo
        pessoa@exemplo.com | (11) 91234-5678

        Desenvolvedor com 8 anos de experiência em .NET e C#.

        ## Experiência

        Loja Exemplo - Desenvolvedor Sênior (2022 - atual)
        - Liderei a migração de 12 serviços .NET para o Azure AKS (Kubernetes).

        Banco Exemplo - Desenvolvedor Pleno (2019 - 2022)
        - Criei microsserviços em .NET com RabbitMQ para pagamentos.

        ## Habilidades

        C#, .NET, SQL Server, Docker, Kubernetes, Redis
        """;

    private static readonly PersonalProfile Profile = new(Ready, Resume);

    private static AnswerMaterial Find(string question) => ProfileMatcher.Find(Profile, question);

    [Theory]
    [InlineData("Me fale um pouco sobre você.", "Sou desenvolvedor")]
    [InlineData("Pode se apresentar?", "Sou desenvolvedor")]
    [InlineData("Qual é a sua pretensão salarial?", "Busco uma faixa")]
    [InlineData("E o seu maior defeito?", "venho melhorando isso")]
    public void AReadyAnswerIsUsedAsWritten(string question, string expected)
    {
        var material = Find(question);

        Assert.Equal(MaterialKind.ReadyAnswer, material.Kind);
        Assert.Contains(expected, material.Text);
    }

    [Fact]
    public void AGenericKeyPhraseDoesNotCatchAQuestionAboutASubject()
    {
        var material = Find("Fale sobre como você usa Kubernetes.");

        Assert.Equal(MaterialKind.Resume, material.Kind);
        Assert.Contains("Azure AKS", material.Text);
    }

    [Theory]
    [InlineData("Você já trabalhou com Kubernetes em produção?", "Azure AKS")]
    [InlineData("Já usou o RabbitMQ?", "Banco Exemplo")]
    [InlineData("Me conte sobre uma migração que você fez.", "Azure AKS")]
    [InlineData("Você já liderou alguma coisa?", "Liderei")]
    [InlineData("Qual a sua experiência com microsserviços?", "RabbitMQ")]
    public void TheLinesAboutTheSubjectAreChosenWithTheirCompany(string question, string expected)
    {
        var material = Find(question);

        Assert.Equal(MaterialKind.Resume, material.Kind);
        Assert.Contains(expected, material.Text);
        Assert.Contains("Exemplo", material.Text);
        Assert.DoesNotContain("Redis", material.Text);
    }

    [Fact]
    public void ASubjectOfOneJobDoesNotBringTheOther()
    {
        Assert.DoesNotContain("Banco Exemplo", Find("Você conhece Azure?").Text);
    }

    [Theory]
    [InlineData("Você já usou Docker em produção?", "Docker")]
    [InlineData("Tem experiência com SQL Server?", "SQL Server")]
    public void ASkillOnlyListedIsNotTurnedIntoExperience(string question, string listed)
    {
        Assert.Equal(new AnswerMaterial(MaterialKind.SkillList, listed), Find(question));
    }

    [Fact]
    public void ASkillWrittenOnePerLineIsAlsoOnlyListed()
    {
        var profile = new PersonalProfile(string.Empty, "Ferramentas\nDocker\nTerraform\nJira");

        Assert.Equal(MaterialKind.SkillList, ProfileMatcher.Find(profile, "Você usa Terraform?").Kind);
    }

    [Theory]
    [InlineData("Você tem experiência com React?")]
    [InlineData("Você conhece JavaScript?")]
    [InlineData("Qual é a diferença entre RabbitMQ e Kafka?")]
    [InlineData("O que é Kubernetes?")]
    [InlineData("E por quê?")]
    public void WithoutALineAboutItOrForAConceptNothingIsChosen(string question)
    {
        Assert.Equal(AnswerMaterial.Nothing, Find(question));
    }

    [Fact]
    public void AnOpeningQuestionWithoutAReadyAnswerUsesTheTopOfTheResumeWithoutContacts()
    {
        var material = ProfileMatcher.Find(new PersonalProfile(string.Empty, Resume), "Me fale sobre sua trajetória.");

        Assert.Equal(MaterialKind.Resume, material.Kind);
        Assert.StartsWith("Desenvolvedor com 8 anos", material.Text);
        Assert.DoesNotContain("@", material.Text);
        Assert.DoesNotContain("91234", material.Text);
    }

    /// <summary>As copied from a PDF: no blank lines, dates under the company, sentences broken in the middle.</summary>
    private const string Pasted = """
        PESSOA EXEMPLO
        RESUMO
        Pessoa desenvolvedora com 10 anos de experiência, com foco em C# e arquitetura de sistemas
        distribuídos.
        HABILIDADES
        Linguagens: C#, JavaScript, TypeScript, SQL
        Cloud e DevOps: AWS, Docker, Terraform
        EXPERIÊNCIA
        Seguradora Modelo — Tech Lead
        jan/2022 – atual
        • Liderança técnica de um time de 6 pessoas no produto de sinistros.
        • Redesenho do monólito em microsserviços, filas, jobs e relatórios.
        Varejo Modelo — Desenvolvimento
        mar/2018 – dez/2021
        • Desenvolvi APIs, filas, jobs e relatórios do e-commerce.
        FORMAÇÃO
        Sistemas de Informação — Universidade Exemplo, 2016
        """;

    private static AnswerMaterial FindInPasted(string question) =>
        ProfileMatcher.Find(new PersonalProfile(string.Empty, Pasted), question);

    [Theory]
    [InlineData("Você já liderou um time?", "Seguradora Modelo — Tech Lead\njan/2022 – atual\n• Liderança técnica")]
    [InlineData("O que você fez na Seguradora Modelo?", "Seguradora Modelo — Tech Lead\njan/2022 – atual\n• Liderança")]
    [InlineData("Já trabalhou no varejo?", "Varejo Modelo — Desenvolvimento\nmar/2018 – dez/2021\n• Desenvolvi APIs")]
    [InlineData("Qual é a sua formação?", "Universidade Exemplo")]
    [InlineData("Quantos anos você tem de C#?", "10 anos de experiência, com foco em C# e arquitetura de sistemas distribuídos.")]
    public void APastedResumeKeepsTheCompanyAndRejoinsBrokenSentences(string question, string expected)
    {
        var material = FindInPasted(question);

        Assert.Equal(MaterialKind.Resume, material.Kind);
        Assert.Contains(expected, material.Text);
        Assert.DoesNotContain("Linguagens:", material.Text);
    }

    [Theory]
    [InlineData("Você já usou Docker?", "Docker")]
    [InlineData("Conhece TypeScript?", "TypeScript")]
    public void ALabelledListInsideThePastedTextIsStillOnlyAList(string question, string listed)
    {
        Assert.Equal(new AnswerMaterial(MaterialKind.SkillList, listed), FindInPasted(question));
    }

    [Fact]
    public void TheIntroductionOfAPastedResumeSkipsTitlesAndLists()
    {
        var material = FindInPasted("Me fala um pouco sobre você.");

        Assert.StartsWith("Pessoa desenvolvedora com 10 anos", material.Text);
        Assert.Contains("Seguradora Modelo", material.Text);
        Assert.DoesNotContain("HABILIDADES", material.Text);
        Assert.DoesNotContain("Linguagens", material.Text);
    }

    [Fact]
    public void FromALongBlockOnlyTheMatchingLinesAndTheirDatedLineAreSent()
    {
        var filler = string.Join('\n', Enumerable.Range(1, 12).Select(n => $"- Atendi o cliente número {n} em chamados de suporte."));
        var pasted = $"Empresa Um (2020 - 2022)\n{filler}\nEmpresa Dois (2018 - 2020)\n- Publiquei relatórios no Power BI.\n{filler}";

        var material = ProfileMatcher.Find(new PersonalProfile(string.Empty, pasted), "Você já usou Power BI?");

        Assert.Equal("Empresa Dois (2018 - 2020)\n- Publiquei relatórios no Power BI.", material.Text);
    }

    [Fact]
    public void TheExcerptStaysShortSoTheAnswerStaysFast()
    {
        var jobs = string.Join("\n\n", Enumerable.Range(1, 20).Select(n => $"Empresa {n} (2020)\n- Mantive APIs em Java para o produto {n}."));

        var material = ProfileMatcher.Find(new PersonalProfile(string.Empty, jobs), "Você trabalha com Java?");

        Assert.True(material.Text.Length <= 600);
        Assert.Contains("Empresa 1 (2020)", material.Text);
    }

    [Theory]
    [InlineData("E por quê?", true)]
    [InlineData("Como foi isso?", true)]
    [InlineData("E por que você escolheria ele?", true)]
    [InlineData("E por que você escolheria?", true)]
    [InlineData("E como ela funciona por dentro?", true)]
    [InlineData("O que você acha deles?", true)]
    [InlineData("Você tem experiência com React?", false)]
    [InlineData("Como você escolheria entre SQL e NoSQL?", false)]
    [InlineData("Me fale sobre você.", false)]
    public void OnlyAQuestionThatPointsBackIsAFollowUp(string question, bool expected)
    {
        Assert.Equal(expected, ProfileMatcher.IsFollowUp(question));
    }

    [Fact]
    public void TheNamesOfTheResumeAreOfferedToTheTranscription()
    {
        var names = ProfileMatcher.Names(Resume);

        foreach (var expected in new[] { "SQL Server", "Docker", "Redis", "RabbitMQ", "AKS", "Kubernetes", "Azure", ".NET" })
        {
            Assert.Contains(expected, names);
        }

        Assert.DoesNotContain("Liderei", names);
        Assert.DoesNotContain(names, name => name.Contains('@'));
    }

    [Theory]
    [InlineData("e como foi isso.", true)]
    [InlineData("Por que.", true)]
    [InlineData("O que mais.", true)]
    [InlineData("Entendi bastante.", false)]
    [InlineData("É isso mesmo.", false)]
    public void AQuestionIsRecognisedWithoutItsQuestionMark(string speech, bool expected)
    {
        Assert.Equal(expected, ProfileMatcher.StartsLikeAQuestion(speech));
    }

    [Fact]
    public void WithoutAProfileNothingIsChosen()
    {
        Assert.Equal(AnswerMaterial.Nothing, ProfileMatcher.Find(null, "Você já usou Kafka?"));
    }

    [Theory]
    [InlineData("Você já usou Kafka?")]
    [InlineData("Já trabalhou com Kubernetes em produção?")]
    [InlineData("Você tem experiência com mensageria?")]
    [InlineData("Qual a sua experiência com microsserviços?")]
    [InlineData("Quanto tempo você trabalha com .NET?")]
    [InlineData("Onde você trabalhou antes?")]
    [InlineData("Me fale sobre você.")]
    [InlineData("Pode se apresentar?")]
    [InlineData("Conte uma situação em que você discordou do time.")]
    [InlineData("Quais são os seus pontos fortes?")]
    [InlineData("Qual é a sua pretensão salarial?")]
    [InlineData("Por que você saiu do último emprego?")]
    public void OnlyTheParticipantKnowsTheAnswerToAQuestionAboutTheirHistory(string question)
    {
        Assert.True(ProfileMatcher.IsAboutMyHistory(question));
    }

    [Theory]
    [InlineData("O que é uma API REST?")]
    [InlineData("Qual a diferença entre processo e thread?")]
    [InlineData("Como você garante a qualidade do código?")]
    [InlineData("Como você garante alta disponibilidade?")]
    [InlineData("Como funciona o garbage collector?")]
    [InlineData("Por que usar uma fila em vez de uma chamada direta?")]
    [InlineData("Quanto tempo leva um deploy?")]
    [InlineData("Entendi o seu ponto, qual seria a alternativa?")]
    [InlineData("Cite um exemplo de padrão de projeto.")]
    [InlineData("Conte um caso de uso de cache.")]
    [InlineData("Como você abordaria um bug em produção?")]
    public void AQuestionAboutAnApproachOrAConceptIsNotAboutTheirHistory(string question)
    {
        Assert.False(ProfileMatcher.IsAboutMyHistory(question));
    }

    [Theory]
    [InlineData("Conte uma situação em que você discordou do time.", true, false)]
    [InlineData("Já passou por um conflito no time?", true, false)]
    [InlineData("Quais são os seus pontos fortes?", false, true)]
    [InlineData("Qual é a sua pretensão salarial?", false, true)]
    [InlineData("Você já usou Kafka?", false, false)]
    public void ABehavioralOrPersonalQuestionHasNoTechnicalSubjectToExplain(string question, bool behavioral, bool personal)
    {
        Assert.Equal(behavioral, ProfileMatcher.IsBehavioral(question));
        Assert.Equal(personal, ProfileMatcher.IsPersonal(question));
    }

    [Theory]
    [InlineData("Você já usou Kubernetes em produção?", "Kubernetes")]
    [InlineData("Qual a sua experiência com .NET e RabbitMQ?", ".NET|RabbitMQ")]
    [InlineData("Me fale sobre você.", "")]
    [InlineData("Você tem experiência com mensageria?", "mensageria")]
    public void TheSubjectsAreNamedAsTheyWereSaid(string question, string expected)
    {
        var subjects = ProfileMatcher.SubjectWords(question);

        Assert.Equal(expected.Length == 0 ? [] : expected.Split('|'), subjects);
    }
}
