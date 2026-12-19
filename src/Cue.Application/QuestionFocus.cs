using System.Text.RegularExpressions;

namespace Cue.Application;

/// <summary>Why a sentence was taken as a question.</summary>
public enum QuestionSignal
{
    None,

    /// <summary>It ends with a question mark.</summary>
    Mark,

    /// <summary>A request: "me fale sobre", "pode explicar", "queria saber".</summary>
    Request,

    /// <summary>It speaks to the participant: "você já usou", "sua experiência com".</summary>
    Direct,

    /// <summary>It starts with an interrogative word, as the fast transcription often ends a question with a period.</summary>
    Opening,

    /// <summary>The participant asked for an answer to what was just heard.</summary>
    Forced,
}

/// <summary>The question found in what was heard, and what was said before it.</summary>
/// <param name="Question">What to answer: the last question, with what the speaker added to it, at most 60 words.</param>
/// <param name="Before">Up to 40 words said before the question, for the ones that depend on it ("e por quê?").</param>
/// <param name="EndsWithMark">The last thing heard is a question that ends with a mark: the speaker has finished it.</param>
public sealed record FocusedQuestion(QuestionSignal Signal, string Question, string Before, bool EndsWithMark)
{
    public static FocusedQuestion None { get; } = new(QuestionSignal.None, string.Empty, string.Empty, false);

    public bool HasQuestion => Signal != QuestionSignal.None;
}

/// <summary>
/// Finds the question in what the other side said. Everything from the computer sound used to be "the question", so a
/// speaker explaining something for a minute was answered as if each word was asked. Here only a sentence that asks is
/// one, in code: a small model cannot be trusted to tell the difference and it costs seconds to ask it.
/// </summary>
public static partial class QuestionFocus
{
    public const int MaxQuestionWords = 60;
    public const int MaxBeforeWords = 40;
    public const int ForcedWords = 40;

    /// <summary>A sentence longer than this without a question mark is an explanation, not a question.</summary>
    private const int MaxUnmarkedWords = 25;

    /// <summary>A fragment this short between two questions belongs to them ("Em um cenário de pagamentos.").</summary>
    private const int MaxFragmentWords = 8;

    /// <summary>Without a question mark, an interrogative word starts a question when the sentence is this short...</summary>
    private const int MaxOpeningWordsAnyway = 6;

    /// <summary>...or this short and the speaker is not telling something of their own; a longer one must also say "você".</summary>
    private const int MaxOpeningWordsAlone = 12;

    private const int MaxHistoryWords = 14;

    private static readonly HashSet<string> SecondPerson = new(StringComparer.Ordinal)
    {
        "voce", "voces", "vc", "vcs", "seu", "sua", "seus", "suas", "te", "ce", "tu", "teu", "tua",
    };

    private static readonly HashSet<string> FirstPerson = new(StringComparer.Ordinal)
    {
        "eu", "nos", "gente", "nosso", "nossa", "nossos", "nossas", "meu", "minha", "meus", "minhas",
    };

    public static FocusedQuestion Find(string heard)
    {
        var units = Split(heard).Select(Classify).ToList();
        var last = units.FindLastIndex(unit => unit.Signal != QuestionSignal.None);
        if (last < 0)
        {
            return FocusedQuestion.None;
        }

        var first = last;
        while (first > 0)
        {
            if (units[first - 1].Signal != QuestionSignal.None
                || (first >= 2 && units[first - 2].Signal != QuestionSignal.None && units[first - 1].WordCount <= MaxFragmentWords))
            {
                first--;
                continue;
            }

            break;
        }

        var asked = Tokens(string.Join(' ', units.Skip(first).Take(last - first + 1).Select(unit => unit.Text)));
        var added = Tokens(string.Join(' ', units.Skip(last + 1).Select(unit => unit.Text)));
        var words = asked.Count >= MaxQuestionWords
            ? asked.TakeLast(MaxQuestionWords).ToList()
            : asked.Concat(added.Take(MaxQuestionWords - asked.Count)).ToList();
        var before = Tokens(string.Join(' ', units.Take(first).Select(unit => unit.Text))).TakeLast(MaxBeforeWords);

        return new FocusedQuestion(
            units[last].Signal,
            string.Join(' ', words),
            string.Join(' ', before),
            last == units.Count - 1 && units[last].Signal == QuestionSignal.Mark);
    }

    /// <summary>The end of what was heard, from a sentence start when it fits: for when the participant asks for an answer.</summary>
    public static string Tail(string heard, int maxWords = ForcedWords)
    {
        var kept = new List<string>();
        var count = 0;
        foreach (var sentence in Split(heard).AsEnumerable().Reverse())
        {
            var size = Tokens(sentence).Count;
            if (kept.Count > 0 && count + size > maxWords)
            {
                break;
            }

            kept.Insert(0, sentence);
            count += size;
        }

        return string.Join(' ', Tokens(string.Join(' ', kept)).TakeLast(maxWords));
    }

    private static Unit Classify(string sentence)
    {
        var tagged = TagQuestion().Match(sentence);
        var core = tagged.Success ? sentence[..tagged.Index] : sentence;
        var marked = !tagged.Success && sentence.TrimEnd().TrimEnd('.', '!', '…').EndsWith('?');
        var words = ProfileMatcher.Words(core).ToList();
        var none = new Unit(sentence, QuestionSignal.None, words.Count);
        if (words.Count == 0)
        {
            return none;
        }

        var plain = " " + string.Join(' ', words) + " ";
        if (Chatter().IsMatch(plain) || (words.Count <= 5 && Check().IsMatch(plain)))
        {
            return none;
        }

        var opening = ProfileMatcher.StartsLikeAQuestion(core);
        if (marked && ((words.Count >= 3 && words.Distinct().Count() >= 2) || (words.Count >= 2 && opening)))
        {
            return none with { Signal = QuestionSignal.Mark };
        }

        // Without a mark, a long stretch is someone explaining, and "como a gente já falou" is not asking.
        if (words.Count > MaxUnmarkedWords || words.Count < 3 && !opening)
        {
            return none;
        }

        if (words.Count >= 3 && Request().IsMatch(plain))
        {
            return none with { Signal = QuestionSignal.Request };
        }

        var speaksOfThemselves = words.Take(3).Any(FirstPerson.Contains);
        if (words.Count >= 3
            && (Direct().IsMatch(plain)
                || (words.Count <= MaxHistoryWords && !speaksOfThemselves && ProfileMatcher.IsAboutMyHistory(core))))
        {
            return none with { Signal = QuestionSignal.Direct };
        }

        return Opens(core, plain, words, opening) ? none with { Signal = QuestionSignal.Opening } : none;
    }

    private static bool Opens(string core, string plain, List<string> words, bool opening)
    {
        if (opening)
        {
            var start = words[0] is "e" or "mas" or "entao" ? 1 : 0;
            if (words.Count > start && words[start] == "porque")
            {
                return words.Count <= 4;
            }

            // "Como a gente poderia melhorar isso" asks, "Como eu disse antes, a gente usa Kafka" does not. A long one
            // needs more: "qual", "quanto" and "o que" almost always ask, "como" and "quando" often start a statement.
            var speaksOfThemselves = words.Take(5).Any(FirstPerson.Contains);
            if (words.Count <= MaxOpeningWordsAnyway
                || (!speaksOfThemselves
                    && (words.Count <= MaxOpeningWordsAlone || words.Any(SecondPerson.Contains) || SentenceOpening().IsMatch(plain))))
            {
                return true;
            }
        }

        // "Entendi o seu ponto, qual seria a alternativa": a question after a comma.
        return core.Split(',').Skip(1).Any(clause =>
            ProfileMatcher.Words(clause).Count() >= 3 && StrongOpening().IsMatch(" " + string.Join(' ', ProfileMatcher.Words(clause)) + " "));
    }

    /// <summary>
    /// Sentences end at "?" and "!", and at a period or ellipsis only when the next one starts with a capital letter or a
    /// digit: the fast transcription puts periods at the pauses, in the middle of a sentence. "node.js" and "3.5" stay whole.
    /// </summary>
    private static List<string> Split(string text)
    {
        var sentences = new List<string>();
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (!IsTerminator(text[i]))
            {
                i++;
                continue;
            }

            var end = i;
            var strong = false;
            while (end < text.Length && IsTerminator(text[end]))
            {
                strong |= text[end] is '?' or '!';
                end++;
            }

            var next = end;
            while (next < text.Length && char.IsWhiteSpace(text[next]))
            {
                next++;
            }

            var inWord = next == end && next < text.Length;
            var closes = next >= text.Length || (!inWord && (strong || char.IsUpper(text[next]) || char.IsDigit(text[next])));
            if (closes)
            {
                Add(sentences, text[start..end]);
                start = next;
            }

            i = end;
        }

        if (start < text.Length)
        {
            Add(sentences, text[start..]);
        }

        return sentences;
    }

    private static bool IsTerminator(char c) => c is '.' or '?' or '!' or '…';

    private static void Add(List<string> sentences, string text)
    {
        if (text.Trim() is { Length: > 0 } trimmed)
        {
            sentences.Add(trimmed);
        }
    }

    private static List<string> Tokens(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();

    private sealed record Unit(string Text, QuestionSignal Signal, int WordCount);

    // ", né?", ", certo?", ", entendeu?": it asks for agreement, not for an answer.
    [GeneratedRegex(
        @",\s*(n[eé]( n[aã]o)?|sabe|t[aá]( bom| certo| ok)?|certo|entendeu|entende|ok|okay|viu|beleza|n[aã]o( [eé])?|combinado|correto|[eé] isso)\s*\?+\s*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex TagQuestion();

    // Said to check the call, not to ask something: "tudo bem?", "consegue me ouvir?", "posso começar?".
    [GeneratedRegex(
        @"^ ((oi|ola|e|entao|bom dia|boa tarde|boa noite) )*(tudo (bem|certo|bom|tranquilo)|como (vai|vao|esta|ta|tem passado)( voce| vc| ai)?|beleza|"
        + @"(posso|podemos|vamos|vamo) (comecar|iniciar|seguir|prosseguir|continuar))( com voce| voce| vc| ai| contigo| agora| entao| hoje)* $"
        + @"|\b(me|a gente) (ouve|ouvem|escuta|escutam|ve|veem)\b|\b(consegue|conseguem|pode|podem) (me )?(ouvir|escutar)\b"
        + @"|\b(consegue|conseguem|pode|podem) me ver\b"
        + @"|\b(esta|estao) (me )?(ouvindo|escutando|vendo)\b|\b(mutado|no mudo|ouvindo bem|escutando bem)\b"
        + @"|\b(compartilh\w+|ver|veja) (a |sua |minha )?tela\b")]
    private static partial Regex Chatter();

    // "Faz sentido?", "ficou claro?": a check of the call, but only in a short sentence ("faz sentido usar Kafka aqui?" asks).
    [GeneratedRegex(@"\b(faz|fez|fazia) sentido\b|\bficou claro\b|\bdeu pra entender\b|\b(entendeu|compreendeu)\b|\bta claro\b")]
    private static partial Regex Check();

    // "Me fale sobre...", "pode explicar...", "queria saber...": asking in the form of an order or a wish.
    [GeneratedRegex(
        @"\b(me|nos) (fale|fala|conte|conta|explique|explica|diga|diz|descreva|detalhe|detalha|apresente|mostre|de|da)\b"
        + @"|\b(pode|poderia|podia|consegue|conseguiria) (me |nos )?(falar|contar|explicar|descrever|dizer|detalhar|citar|mostrar|apresentar|comentar|exemplificar)\b"
        + @"|\b(queria|gostaria de|gostaria|quero|preciso|adoraria) (que voce )?(saber|entender|ouvir|conhecer)\b"
        + @"|^ ((entao|agora|e|bom|ai|ok|certo|bem|vamos la|pois e) )*(fale|conte|explique|descreva|diga|detalhe|apresente|cite|exemplifique|comente)\b"
        + @"|^ ((entao|agora|e|bom|ai|ok|certo|bem) )*(fala|conta|explica|diz) (um pouco|mais|sobre|pra gente|para a gente|pra mim|como|por que|o que)\b"
        + @"|\b(se apresente|se apresentar|se apresenta|apresente se)\b")]
    private static partial Regex Request();

    // "Você já usou...", "você faria...", "sua experiência com...": said to the participant.
    [GeneratedRegex(
        @"\b(voce|voces|vc|ce|tu) (ja (?!deve |vai |pode |esta )|tambem ja |realmente |chegou a |costuma |prefere |acha |acredita |conhece |"
        + @"sabe\b(?! que)|usa |usou |usava |trabalha |trabalhou |trabalhava |atua |atuou |atuava |passou |lidou |"
        + @"tem (experiencia|conhecimento|contato|familiaridade|vivencia|ideia|alguma|algum|algo) |\w+(ria|rias|riam)\b)"
        + @"|\b(ja|alguma vez) (trabalhou|usou|atuou|liderou|fez|teve|passou|lidou|mexeu|implementou|desenvolveu|migrou|criou|montou|participou|viu|enfrentou|precisou)\b"
        + @"|\b(sua|suas|seu|seus) (experiencia|experiencias|opiniao|visao|abordagem|estrategia)\b")]
    private static partial Regex Direct();

    // After a comma "o que" is more often "..., o que significa que...", so only these ask there.
    [GeneratedRegex(@"^ ((e|mas|entao) )?(qual|quais|quanto|quantos|quanta|quantas|por que) ")]
    private static partial Regex StrongOpening();

    [GeneratedRegex(@"^ ((e|mas|entao) )?(qual|quais|quanto|quantos|quanta|quantas|por que|o que) ")]
    private static partial Regex SentenceOpening();
}
