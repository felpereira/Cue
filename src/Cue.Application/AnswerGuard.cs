using System.Text.RegularExpressions;

namespace Cue.Application;

/// <summary>How the model is told to answer.</summary>
public enum AnswerStyle
{
    /// <summary>An approach or an opinion: first person, present tense, no story.</summary>
    Generic,

    /// <summary>A question about the participant's history without a line in the resume: only the subject is explained.</summary>
    Concept,

    /// <summary>The lines of the resume go with the question and are repeated in first person.</summary>
    Resume,
}

public enum Violation
{
    None,

    /// <summary>It claims something about the participant that no file says.</summary>
    Experience,

    /// <summary>It talks about the question, the transcription or what it was given instead of answering.</summary>
    Meta,
}

/// <summary>
/// The safety net of the answer. The prompt asks the model not to invent the participant's past and not to comment
/// on the question, and a small local model does both anyway, so the text is also checked in code while it arrives.
/// </summary>
public static partial class AnswerGuard
{
    /// <summary>Few words say little: a sentence is shown only after this many, enough to tell "Eu tenho experiência com".</summary>
    private const int MinWordsToShow = 4;

    public static Violation Check(string text, AnswerStyle style)
    {
        var plain = Plain(text);
        if (Meta().IsMatch(plain))
        {
            return Violation.Meta;
        }

        // With lines of the resume the claims are the participant's own, and must be repeated.
        if (style == AnswerStyle.Resume)
        {
            return Violation.None;
        }

        return Claims().IsMatch(plain) || (style == AnswerStyle.Concept && SaysI().IsMatch(plain))
            ? Violation.Experience
            : Violation.None;
    }

    /// <summary>
    /// How much of the text may be shown while it is still being written: the finished sentences, and the one in
    /// progress once it has enough words to be checked.
    /// </summary>
    public static int Releasable(string text)
    {
        var finished = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ends = text[i] is '.' or '!' or '?' or '\n' or ':' or ';';
            if (ends && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1])))
            {
                finished = i + 1;
            }
        }

        var open = text[finished..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return open >= MinWordsToShow ? text.Length : finished;
    }

    /// <summary>Lower case, without accents or punctuation, with a space at each end for the patterns.</summary>
    private static string Plain(string text) => " " + string.Join(' ', ProfileMatcher.Words(text)) + " ";

    // What the participant would have done or been, said by the model without being told. Applied to the text without accents.
    [GeneratedRegex(
        @"\b(tenho|temos|tive|tivemos|possuo|acumulo) ([a-z]+ ){0,3}(experiencia|vivencia|contato|familiaridade)\b"
        + @"|\bja (usei|trabalhei|atuei|liderei|fiz|implementei|desenvolvi|migrei|criei|montei|participei|passei|lidei|mexi|"
        + @"configurei|projetei|construi|entreguei|resolvi|otimizei|enfrentei|precisei|tive)\b"
        + @"|\b(trabalhei|atuei|liderei|implementei|desenvolvi|migrei|projetei|construi|entreguei|otimizei|configurei|participei|"
        + @"utilizei|usei|criei|montei|conduzi|gerenciei|coordenei|estagiei|cursei|estudei|me formei|formei me)\b"
        + @"|\b(trabalho|atuo) (na|no|numa|num|para a|para o|pela|pelo) [a-z]"
        + @"|\b(eu|que|ja) domino\b|\bdominei\b"
        + @"|\bminha (experiencia|vivencia) (com|em|como|no|na|nos|nas|me|ao|nesse|nessa)\b"
        + @"|\b(sou|fui|era|estava) (um |uma )?(desenvolvedor|desenvolvedora|engenheiro|engenheira|analista|arquiteto|arquiteta|lider|"
        + @"gerente|especialista|formado|formada|graduado|graduada|programador|programadora)\b"
        + @"|\b(\d+|um|dois|tres|quatro|cinco|seis|sete|oito|nove|dez|doze|quinze|vinte|varios|muitos|alguns) anos de "
        + @"(experiencia|carreira|mercado|atuacao|trabalho|estrada|vivencia)\b"
        + @"|\bha (\d+|um|dois|tres|quatro|cinco|seis|sete|oito|nove|dez|varios|muitos|alguns) anos (que )?(trabalho|atuo|uso|mexo|lido|desenvolvo)\b"
        + @"|\bno meu (ultimo|atual|antigo|primeiro|anterior|time|projeto|emprego|trabalho|cargo)\b"
        + @"|\bna minha (ultima|atual|antiga|primeira|anterior|empresa|equipe)\b"
        + @"|\b(na|em) (minha|nossa) (empresa|equipe)\b|\bno nosso time\b|\baqui na (empresa|equipe)\b"
        + @"|\bformado em\b|\bgraduado em\b")]
    private static partial Regex Claims();

    // "Eu uso Kubernetes para...": in an explanation of the subject, any "eu" at the start of a sentence is the participant.
    [GeneratedRegex(@"^ eu |\b(eu|nos) (uso|usamos|trabalho|trabalhamos|costumo|costumamos|faco|fazemos|utilizo|utilizamos) ")]
    private static partial Regex SaysI();

    // Talking about the question or the text instead of answering it, or about not knowing the participant.
    [GeneratedRegex(
        @"\bnao (entendi|compreendi|consegui entender|ficou claro)\b|\bnao sei nada sobre\b|\bnao tenho (nenhuma )?(informac|dados sobre)"
        + @"|\b(seu|meu) passado\b|\b(a|sua|essa|esta|nesta|nessa|dessa|desta|uma) pergunta\b|\btranscricao\b|\btranscrito\b"
        + @"|\bo texto (recebido|fornecido)\b|\bno (seu|meu) curriculo\b|\bcomo (um )?(assistente|modelo|ia|inteligencia artificial)\b"
        + @"|\bsou (um )?(assistente|modelo de linguagem|ia)\b|\bdesculp\w+")]
    private static partial Regex Meta();
}
