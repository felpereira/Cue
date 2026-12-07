using System.Text;
using System.Text.RegularExpressions;
using Cue.Application;
using Cue.Application.Ports;
using Microsoft.Extensions.Logging;

namespace Cue.Infrastructure.Prompts;

/// <summary>
/// Reads each prompt from an editable .md file at every use. Missing files are created with the default text and
/// are never overwritten. Text inside HTML comments is ignored, so the files can carry instructions for the user.
/// </summary>
public sealed partial class MarkdownPromptProvider : IPromptProvider
{
    private readonly string directory;
    private readonly ILogger<MarkdownPromptProvider> logger;

    public MarkdownPromptProvider(string directory, ILogger<MarkdownPromptProvider> logger)
    {
        this.directory = directory;
        this.logger = logger;
        foreach (var kind in Enum.GetValues<PromptKind>())
        {
            SeedIfMissing(kind);
        }
    }

    public string Get(PromptKind kind)
    {
        var fallback = PromptDefaults.For(kind);
        var path = PathFor(kind);
        try
        {
            if (!File.Exists(path))
            {
                SeedIfMissing(kind);
                return fallback;
            }

            var text = Clean(File.ReadAllText(path, Encoding.UTF8));
            if (text.Length > 0)
            {
                return text;
            }

            logger.LogWarning("Prompt file {Path} is empty; using the built-in prompt.", path);
            return fallback;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Prompt file {Path} could not be read; using the built-in prompt.", path);
            return fallback;
        }
    }

    private static string Clean(string raw) => HtmlComment().Replace(raw, string.Empty).Trim();

    private string PathFor(PromptKind kind) => Path.Combine(directory, FileName(kind));

    private static string FileName(PromptKind kind) => kind switch
    {
        PromptKind.Questions => "perguntas.md",
        PromptKind.Summary => "resumo.md",
        PromptKind.PartialNotes => "notas-parciais.md",
        PromptKind.Improvement => "melhoria.md",
        PromptKind.Answer => "resposta.md",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private void SeedIfMissing(PromptKind kind)
    {
        var path = PathFor(kind);
        try
        {
            if (File.Exists(path))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            File.WriteAllText(path, Header(kind) + "\n\n" + PromptDefaults.For(kind) + "\n", new UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Prompt file {Path} could not be created; the built-in prompt is used.", path);
        }
    }

    private static string Header(PromptKind kind)
    {
        const string common =
            "Edite o texto abaixo quando quiser: o Cue lê este arquivo a cada uso. " +
            "Texto dentro de comentários HTML como este é ignorado. Se o arquivo ficar vazio, vale o texto padrão.";
        var extra = kind switch
        {
            PromptKind.Questions => " Mantenha a resposta em JSON {\"perguntas\":[...]}; sem isso nenhuma pergunta aparece.",
            PromptKind.Improvement => " A resposta deve ser só o texto corrigido da fala; se vier com comentários, eles entram na transcrição.",
            PromptKind.Summary => " Mantenha a resposta em JSON com as chaves contexto, decisoes, acoes, duvidas_em_aberto e termos_explicados; sem isso o resumo sai em um bloco só.",
            PromptKind.Answer => " Usado no modo pergunta: você lê a resposta em voz alta, então peça frases curtas e sem Markdown.",
            _ => " Usado só em reuniões longas, para resumir cada parte antes do resumo final.",
        };
        return "<!-- " + common + extra + " -->";
    }

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();
}
