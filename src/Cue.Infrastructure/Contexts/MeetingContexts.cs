using System.Text;
using System.Text.RegularExpressions;

namespace Cue.Infrastructure.Contexts;

/// <summary>A meeting context file: <see cref="Id"/> is the file name without extension, <see cref="Title"/> the first heading.</summary>
public sealed record MeetingContextInfo(string Id, string Title);

/// <summary>
/// The editable meeting contexts: one .md file each, loaded together with the prompts. The two built-in ones are
/// created only when the folder does not exist yet and are never overwritten. To add one, drop a new .md file in the folder
/// (or use the tray menu). Text inside HTML comments is ignored.
/// </summary>
public sealed partial class MeetingContexts
{
    public const string JobInterviewId = "entrevista-de-emprego";
    public const string TechnicalMeetingId = "reuniao-tecnica-arquitetura";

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
                .Select(id => new MeetingContextInfo(id, TitleOf(id)))
                .ToList();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The context text without comments, or null when there is no such file or it is empty.</summary>
    public string? Read(string? id)
    {
        var raw = ReadRaw(id);
        if (raw is null)
        {
            return null;
        }

        var clean = Clean(raw);
        return clean.Length > 0 ? clean : null;
    }

    /// <summary>
    /// The short term list from the line "Vocabulário para transcrição: a, b, c" of the context, for the Whisper
    /// initial prompt, or null when there is none. It is capped so it fits the part of the prompt Whisper reads.
    /// </summary>
    public string? ReadVocabulary(string? id)
    {
        var raw = ReadRaw(id);
        if (raw is null)
        {
            return null;
        }

        var match = VocabularyLine().Match(Clean(raw));
        if (!match.Success)
        {
            return null;
        }

        var terms = match.Groups[1].Value.Trim().TrimEnd('.')
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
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
