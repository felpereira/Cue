using System.Text;
using System.Text.RegularExpressions;
using Cue.Application;
using Cue.Application.Ports;

namespace Cue.Infrastructure.Contexts;

/// <summary>
/// A meeting context file: <see cref="Id"/> is the file name without extension, <see cref="Title"/> the first heading and
/// <see cref="HasProfile"/> whether it has a resume or ready answers of its own.
/// </summary>
public sealed record MeetingContextInfo(string Id, string Title, bool HasProfile = false);

/// <summary>
/// The editable meeting contexts: one .md file each, loaded together with the prompts. The built-in ones are
/// created only when the folder does not exist yet and are never overwritten. To add one, drop a new .md file in the folder
/// (or use the tray menu). Text inside HTML comments is ignored.
/// The sections "## Respostas prontas" and "## Currículo" are the participant's own: they are used only to answer
/// questions and never go into a prompt as a whole (the model's context is small).
/// </summary>
public sealed partial class MeetingContexts
{
    public const string JobInterviewId = "entrevista-de-emprego";
    public const string TechnicalMeetingId = "reuniao-tecnica-arquitetura";
    public const string MyResumeId = "meu-curriculo";

    private const int MaxVocabularyCharacters = 500;

    private readonly string folder;

    public MeetingContexts(string folder)
    {
        this.folder = folder;
        SeedDefaults();
    }

    public string Folder => folder;

    public IReadOnlyList<MeetingContextInfo> List()
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return [];
            }

            return Directory.EnumerateFiles(folder, "*.md")
                .Select(file => Path.GetFileNameWithoutExtension(file))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .Select(id => new MeetingContextInfo(id, TitleOf(id), ReadProfile(id) is not null))
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The context text without comments and without the participant's own sections, or null when there is no such
    /// file or nothing is left.
    /// </summary>
    public string? Read(string? id)
    {
        var raw = ReadRaw(id);
        if (raw is null)
        {
            return null;
        }

        var shared = Sections(Clean(raw)).Shared;
        return shared.Length > 0 ? shared : null;
    }

    /// <summary>The participant's own sections, or null when both are empty.</summary>
    public PersonalProfile? ReadProfile(string? id)
    {
        var raw = ReadRaw(id);
        if (raw is null)
        {
            return null;
        }

        var (_, readyAnswers, resume) = Sections(Clean(raw));
        return readyAnswers.Length > 0 || resume.Length > 0 ? new PersonalProfile(readyAnswers, resume) : null;
    }

    /// <summary>
    /// The file whose resume and ready answers are used: the one chosen apart if it has any, else the one of the meeting
    /// context. Null when neither does. Question mode, the vocabulary and the window all ask this, so they agree.
    /// </summary>
    public string? ResolveProfileId(string? profileId, string? contextId) =>
        ReadProfile(profileId) is not null ? profileId : ReadProfile(contextId) is not null ? contextId : null;

    /// <summary>The first heading of the file, or its name; null when there is no such file.</summary>
    public string? TitleOfFile(string? id) => ReadRaw(id) is null ? null : TitleOf(id!);

    /// <summary>
    /// The short term list for the Whisper initial prompt: the line "Vocabulário para transcrição: a, b, c" of the
    /// context, followed by the names found in the resume in use (the one chosen apart, or the context's own); null
    /// when there is neither. It is capped so it fits the part of the prompt Whisper reads.
    /// </summary>
    public string? ReadVocabulary(string? id, string? profileId = null)
    {
        var raw = ReadRaw(id);
        var resumeId = ResolveProfileId(profileId, id);
        if (raw is null && resumeId is null)
        {
            return null;
        }

        var match = raw is null ? Match.Empty : VocabularyLine().Match(Clean(raw));
        var written = match.Success
            ? match.Groups[1].Value.Trim().TrimEnd('.')
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];
        var resume = resumeId is not null && ReadRaw(resumeId) is { } resumeRaw ? Sections(Clean(resumeRaw)).Resume : string.Empty;
        var terms = written.Concat(ProfileMatcher.Names(resume)).Distinct(StringComparer.OrdinalIgnoreCase);
        var result = new StringBuilder();
        foreach (var term in terms)
        {
            if (result.Length + term.Length + 2 > MaxVocabularyCharacters)
            {
                break;
            }

            result.Append(result.Length == 0 ? term : ", " + term);
        }

        return result.Length == 0 ? null : result.ToString();
    }

    /// <summary>Creates a new context from the template and returns its path.</summary>
    public string CreateNew()
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "novo-contexto.md");
        for (var number = 2; File.Exists(path); number++)
        {
            path = Path.Combine(folder, $"novo-contexto-{number}.md");
        }

        File.WriteAllText(path, Template, new UTF8Encoding(false));
        return path;
    }

    private string? ReadRaw(string? id)
    {
        // Only a bare file name is accepted, so an id can never point outside the folder.
        if (string.IsNullOrWhiteSpace(id) || id != Path.GetFileName(id))
        {
            return null;
        }

        try
        {
            var path = Path.Combine(folder, id + ".md");
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string TitleOf(string id)
    {
        var heading = ReadRaw(id) is { } raw ? Heading().Match(Clean(raw)) : Match.Empty;
        return heading.Success ? heading.Groups[1].Value.Trim() : id;
    }

    private static string Clean(string raw) => HtmlComment().Replace(raw, string.Empty).Trim();

    private static (string Shared, string ReadyAnswers, string Resume) Sections(string text)
    {
        var shared = new StringBuilder();
        var readyAnswers = new StringBuilder();
        var resume = new StringBuilder();
        var current = shared;
        foreach (var line in text.Split('\n'))
        {
            if (ReadyAnswersHeading().IsMatch(line))
            {
                current = readyAnswers;
                continue;
            }

            if (ResumeHeading().IsMatch(line))
            {
                current = resume;
                continue;
            }

            // A resume is pasted as it comes, headings included; the ready answers end at the next heading.
            if (current == readyAnswers && SectionHeading().IsMatch(line))
            {
                current = shared;
            }

            current.Append(line).Append('\n');
        }

        return (shared.ToString().Trim(), readyAnswers.ToString().Trim(), resume.ToString().Trim());
    }

    private void SeedDefaults()
    {
        try
        {
            if (Directory.Exists(folder))
            {
                return;
            }

            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, JobInterviewId + ".md"), JobInterview, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, TechnicalMeetingId + ".md"), TechnicalMeeting, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(folder, MyResumeId + ".md"), MyResume, new UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without the folder the menu simply lists no contexts.
        }
    }

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"^\s*Vocabul[aá]rio para transcri[cç][aã]o\s*:\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex VocabularyLine();

    [GeneratedRegex(@"^\s*#\s+(.+?)\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*##\s+Respostas prontas\s*:?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReadyAnswersHeading();

    [GeneratedRegex(@"^\s*##\s+(Meu\s+)?Curr[ií]culo\s*:?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ResumeHeading();

    [GeneratedRegex(@"^\s*#{1,2}\s")]
    private static partial Regex SectionHeading();

    private const string MyResume = """
        <!-- Seu contexto com o currículo. O currículo daqui vale em qualquer reunião: escolha-o no menu da bandeja, em "Currículo"
        (ou, para usar também o texto de contexto abaixo, em "Contexto da reunião"). O Cue lê este arquivo a cada uso.

        No modo pergunta, para cada pergunta:
        1. Se ela bate com um item de "Respostas prontas", o seu texto aparece na hora, sem mudar uma palavra.
        2. Senão, o Cue procura no "Currículo" as linhas que falam do assunto, mostra essas linhas na janela e escreve a resposta com elas.
        3. Se não achar nada, a resposta só explica o assunto, sem afirmar que você tem experiência, e a janela sugere
           contar um caso real seu. Perguntas como "fale sobre você" ou "conte uma situação em que..." não chamam o modelo.

        As seções "Respostas prontas" e "Currículo" só são usadas no modo pergunta. O resto do arquivo vai para todos os prompts,
        então deixe curto. Texto dentro de comentários como este é ignorado. -->

        # Entrevista com meu currículo

        Tipo de conversa: entrevista de emprego, em português do Brasil.
        Como responder: de forma simples, direta e confiante.

        <!-- Ajuda a transcrição a escrever os nomes certo. As tecnologias e empresas do currículo abaixo já entram sozinhas:
        aqui vão as que podem ser perguntadas e não estão nele. -->
        Vocabulário para transcrição: currículo, vaga, CLT, PJ, pretensão salarial, tech lead, .NET, C#, Java, Python, React, Angular, AWS, Azure, Docker, Kubernetes, Kafka

        ## Respostas prontas

        <!-- Uma por linha: palavras que aparecem na pergunta (separadas por vírgula), dois pontos e a sua fala.
        Escreva as suas abaixo deste comentário. Exemplos:
        - fale sobre você, se apresente: Sou ...
        - pretensão salarial, salário: Busco ...
        - pontos fortes, ponto forte: ...
        - ponto fraco, defeito: ...
        - por que sair, saiu da empresa: ...
        -->

        ## Currículo

        <!-- Cole seu currículo abaixo deste comentário. Funciona melhor com uma linha em branco entre um emprego e outro,
        com empresa, cargo e datas na primeira linha de cada um, e dizendo em cada item o que você fez com a tecnologia:
        o que só aparece numa lista de habilidades não vira experiência na resposta. -->
        """;

    private const string Template = """
        <!-- Contexto da reunião. Escolha-o no menu da bandeja, em "Contexto da reunião". O Cue junta este texto a todos os prompts
        (melhoria das falas, perguntas e resumo). A linha "Vocabulário para transcrição:" (termos separados por vírgula,
        até uns 500 caracteres) também vai ao Whisper como dica de grafia. Texto dentro de comentários HTML como este é ignorado.
        Escreva em português, como se explicasse a reunião a uma pessoa que vai corrigir a transcrição. -->

        # Nome do contexto (aparece no menu)

        Tipo de conversa: descreva em uma frase.
        Participantes: quem fala e qual o papel de cada um.
        Assunto: do que a reunião trata.
        Vocabulário: nomes, siglas, empresas e termos que o Whisper costuma errar.
        Vocabulário para transcrição: termo1, termo2, termo3
        """;

    private const string JobInterview = """
        <!-- Contexto da reunião. Edite à vontade: o Cue lê este arquivo a cada uso. Texto dentro de comentários HTML é ignorado. -->

        # Entrevista de emprego

        Tipo de conversa: entrevista de emprego, em português do Brasil, com um recrutador ou gestor entrevistando uma pessoa candidata.
        Participantes: quem entrevista (RH, recrutador, líder técnico) e quem é entrevistado (a pessoa candidata).
        Assunto: experiência profissional, formação, projetos anteriores, habilidades técnicas e comportamentais, expectativas de carreira, modelo de trabalho (presencial, híbrido, remoto), pretensão salarial, benefícios e próximos passos do processo seletivo.
        Vocabulário comum: currículo, vaga, processo seletivo, teste técnico, desafio técnico, fit cultural, soft skills, CLT, PJ, pretensão salarial, bônus, stock options, onboarding, período de experiência, feedback, tech lead, squad, sprint, Scrum, Kanban, OKR.
        Nomes de empresas, cargos e tecnologias aparecem em inglês no meio da fala (por exemplo Java, .NET, React, AWS, Azure, Kubernetes, SQL); mantenha-os como são ditos no mercado.
        Perguntas comportamentais costumam seguir o formato STAR (situação, tarefa, ação e resultado).
        Corrija nomes próprios, siglas e tecnologias que o reconhecimento de voz tenha escrito errado, sem mudar o sentido do que foi dito.
        Vocabulário para transcrição: currículo, vaga, CLT, PJ, pretensão salarial, soft skills, onboarding, tech lead, squad, Scrum, Kanban, OKR, Java, .NET, React, AWS, Azure, Kubernetes, SQL
        """;

    private const string TechnicalMeeting = """
        <!-- Contexto da reunião. Edite à vontade: o Cue lê este arquivo a cada uso. Texto dentro de comentários HTML é ignorado. -->

        # Reunião técnica sobre arquitetura de software

        Tipo de conversa: reunião técnica de arquitetura de software, em português do Brasil, entre pessoas de engenharia (desenvolvimento, arquitetura, plataforma, dados).
        Assunto: decisões de arquitetura e seus trade-offs, desenho de sistemas, integração entre serviços, escalabilidade, desempenho, segurança, custo, observabilidade e evolução de sistemas existentes.
        Vocabulário comum: monólito, monólito modular, microsserviços, domínio, bounded context, DDD, hexagonal, clean architecture, CQRS, event sourcing, mensageria, fila, tópico, Kafka, RabbitMQ, outbox, saga, idempotência, consistência eventual, API, REST, gRPC, GraphQL, gateway, cache, Redis, latência, throughput, SLA, SLO, escalabilidade horizontal e vertical, balanceamento de carga, banco relacional, NoSQL, índice, particionamento, sharding, réplica, migração, CI/CD, pipeline, Docker, Kubernetes, observabilidade, logs, métricas, tracing, ADR (registro de decisão de arquitetura), dívida técnica, refatoração, multitenancy, feature flag.
        Termos técnicos em inglês aparecem no meio da fala e devem ser mantidos em inglês, sem tradução; corrija quando o reconhecimento de voz os tiver escrito de forma errada (por exemplo "cafca" é Kafka, "cúbernetes" é Kubernetes).
        Corrija nomes de ferramentas, siglas e termos técnicos sem mudar o sentido do que foi dito.
        Vocabulário para transcrição: Kafka, RabbitMQ, Kubernetes, Docker, CQRS, DDD, event sourcing, microsserviços, gRPC, GraphQL, Redis, outbox, saga, idempotência, SLA, SLO, ADR, CI/CD, observabilidade, multitenancy
        """;
}
