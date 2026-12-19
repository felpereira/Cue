using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cue.Application.Ports;

namespace Cue.Application;

public enum MaterialKind
{
    Nothing,
    ReadyAnswer,
    Resume,
    SkillList,
}

/// <summary>What the participant's own file says about a question.</summary>
public sealed record AnswerMaterial(MaterialKind Kind, string Text)
{
    public static AnswerMaterial Nothing { get; } = new(MaterialKind.Nothing, string.Empty);
}

/// <summary>
/// Picks, in code, what the participant wrote about a question. A small local model asked to decide this itself either
/// ignores the resume or invents experience, so it only ever receives the lines that mention the subject.
/// </summary>
public static partial class ProfileMatcher
{
    private const int MaxExcerptCharacters = 600;
    private const int WholeBlockCharacters = 300;
    private const int LongLineCharacters = 250;

    /// <summary>Endings removed so that "migração", "migrei" and "migrar" are the same subject.</summary>
    private static readonly string[] Endings =
    [
        "amento", "imento", "ancia", "encia", "anca", "ador", "acao", "icao", "ando", "endo", "indo",
        "ado", "ido", "ada", "ida", "ei", "ou", "ar", "er", "ir",
    ];

    /// <summary>
    /// Words that say nothing about the subject of a question. Compared as whole words: by their roots, "forma" would
    /// swallow "formação".
    /// </summary>
    private static readonly HashSet<string> Everyday = Words(
            "a o e ou de da do das dos em no na nos nas um uma uns umas ao aos que como qual quais quando onde quem "
            + "trabalhando trabalharia usando usado usava utilizando fazendo falando contando lidando conhecendo atuando "
            + "porque por para pra com sem sobre entre ate desde mais menos muito pouco ja ainda tambem so la ai aqui ali "
            + "entao bom bem certo legal ok agora hoje favor voce voces eu me mim nos ele ela eles elas seu sua seus suas "
            + "meu minha nosso nossa isso isto aquilo esse essa este nesse nessa desse dessa disso nisso dele dela se ser "
            + "sou sao foi era ter tem teve tinha tenho ha estar esta estao estava pode poderia consegue quero queria "
            + "gostaria fale falar fala conte contar conta diga dizer explique explicar apresente apresentar descreva "
            + "trabalhou trabalha trabalhar trabalhei trabalho experiencia conhece conhecer conhecimento usou usa usar "
            + "usaria utilizou utiliza utilizar fez fazer faz fazia faria feito lidar lida lidou precisou precisa atuou "
            + "atuar mexeu mexer vez vezes ano anos tempo quanto quantos quanta quantas algum alguma algo coisa forma "
            + "maneira exemplo situacao momento caso parte nivel area projeto empresa time equipe producao "
            + "desenvolvimento desenvolvedor sistema software aplicacao codigo tecnologia ferramenta curriculo trajetoria "
            + "carreira historico anterior anteriores atual atualmente dia pergunta gente acha acredita pensa costuma seria "
            + "escolher escolhe escolheu escolheria preferir prefere preferiu preferiria optar optaria "
            + "grande maior melhor principal importante")
        .Select(Singular)
        .ToHashSet();

    /// <summary>Words ignored inside the key phrases of the ready answers.</summary>
    private static readonly HashSet<string> Grammar =
    [
        "me", "um", "uma", "o", "a", "os", "as", "de", "da", "do", "das", "dos", "se", "sobre", "e", "em", "no", "na",
        "para", "pra", "com", "por", "que", "qual", "seu", "sua", "seus", "suas", "pouco",
    ];

    private static readonly HashSet<string> PointingBack =
    [
        "isso", "isto", "aquilo", "disso", "disto", "nisso", "nele", "nela", "dele", "dela", "desse", "dessa",
        "nesse", "nessa", "esse", "essa", "la", "ele", "ela", "eles", "elas", "deles", "delas", "neles", "nelas",
    ];

    private static readonly string[] ConceptPhrases =
    [
        "diferenca entre", "qual a diferenca", "qual e a diferenca", " o que e ", " o que sao ", "como funciona",
        "para que serve", "pra que serve", "o que significa",
    ];

    private static readonly string[] IntroductionPhrases =
    [
        "sobre voce", "de voce", "se apresent", "sua apresentacao", "sua trajetoria", "sua experiencia",
        "suas experiencias", "seu curriculo", "quem e voce", "sua carreira", "seu historico", "sobre sua", "sobre seu",
    ];

    public static AnswerMaterial Find(PersonalProfile? profile, string question)
    {
        if (profile is null)
        {
            return AnswerMaterial.Nothing;
        }

        var subjects = Subjects(question);
        if (ReadyAnswerFor(profile.ReadyAnswers, Words(question).Select(Root).ToHashSet(), subjects.Count > 0) is { } ready)
        {
            return new AnswerMaterial(MaterialKind.ReadyAnswer, ready);
        }

        if (IsAboutAConcept(question))
        {
            return AnswerMaterial.Nothing;
        }

        var blocks = Blocks(profile.Resume);
        if (subjects.Count > 0)
        {
            return About(blocks, subjects);
        }

        var introduction = IsIntroduction(question) ? Introduction(blocks) : string.Empty;
        return introduction.Length > 0 ? new AnswerMaterial(MaterialKind.Resume, introduction) : AnswerMaterial.Nothing;
    }

    /// <summary>The fast transcription often ends a short question with a period, so the first words also tell.</summary>
    public static bool StartsLikeAQuestion(string speech) => QuestionOpening().IsMatch(string.Join(' ', Words(speech)));

    /// <summary>Technologies, companies and other names of the resume, as a spelling hint for the transcription.</summary>
    public static IReadOnlyList<string> Names(string resume)
    {
        var listed = new List<string>();
        var mentioned = new List<string>();
        foreach (var block in Blocks(resume))
        {
            // A line without lower case letters is a section title.
            foreach (var line in block.Lines.Where(line => line.Any(char.IsLower)))
            {
                if (block.OnlyLists(line))
                {
                    listed.AddRange(Split(line[(line.IndexOf(':') + 1)..])
                        .Select(item => item.TrimStart('-', '*', ' '))
                        .Where(item => item.Length is > 1 and <= 25 && item.Split(' ').Length <= 3));
                }
                else
                {
                    mentioned.AddRange(ProperName().Matches(line).Select(match => match.Value.TrimEnd('.')));
                }
            }
        }

        return listed.Concat(mentioned).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True when the question only makes sense together with the previous one ("e por quê?").</summary>
    public static bool IsFollowUp(string question) =>
        Words(question).Any(PointingBack.Contains) || (Subjects(question).Count == 0 && !IsIntroduction(question));

    /// <summary>"O que é...", "qual a diferença...": the answer is an explanation, not the participant's history.</summary>
    public static bool IsAboutAConcept(string question)
    {
        var text = Sentence(question);
        return ConceptPhrases.Any(text.Contains) && !text.Contains(" o que e que ");
    }

    /// <summary>
    /// "Você já usou...", "sua experiência...", "conte uma situação...": only the participant knows the answer. Without
    /// a line of the resume about it, the model must not make one up.
    /// </summary>
    public static bool IsAboutMyHistory(string question)
    {
        var text = Sentence(question);
        return History().IsMatch(text) || Behavioral().IsMatch(text) || Personal().IsMatch(text) || IsIntroduction(question);
    }

    /// <summary>"Conte uma situação em que...": a story of the participant, told in situation, task, action and result.</summary>
    public static bool IsBehavioral(string question) => Behavioral().IsMatch(Sentence(question));

    /// <summary>"Quais são seus pontos fortes?", "pretensão salarial": about the person, with no subject to explain.</summary>
    public static bool IsPersonal(string question) => Personal().IsMatch(Sentence(question));

    /// <summary>"Me fale sobre você": the participant introduces themselves.</summary>
    public static bool IsIntroduction(string question) =>
        Subjects(question).Count == 0 && IntroductionPhrases.Any(Sentence(question).Contains);

    /// <summary>The subjects of a question as they were said ("Kubernetes", ".NET"), to name them in a hint.</summary>
    public static IReadOnlyList<string> SubjectWords(string question)
    {
        var roots = Subjects(question).ToHashSet();
        var found = new List<string>();
        foreach (var token in Token().Matches(question).Select(match => match.Value.TrimEnd('.')))
        {
            var plain = Words(token).FirstOrDefault();
            if (plain is { Length: >= 2 } && !IsEveryday(plain) && roots.Contains(Root(plain))
                && !found.Contains(token, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(token);
            }
        }

        return found;
    }

    private static string Sentence(string text) => " " + string.Join(' ', Words(text)) + " ";

    private static List<string> Subjects(string question) =>
        Words(question).Where(word => word.Length >= 2 && !IsEveryday(word)).Select(Root).Distinct().ToList();

    private static bool IsEveryday(string word) => Everyday.Contains(Singular(word));

    /// <summary>Lower case, without accents, keeping names such as "c#", "c++" and ".net".</summary>
    internal static IEnumerable<string> Words(string text)
    {
        var plain = new string(text.ToLowerInvariant().Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray());
        plain = DotNet().Replace(plain, " .net ");
        plain = CSharp().Replace(plain, "c#");
        plain = plain.Replace("k8s", "kubernetes").Replace("reactjs", "react").Replace("nodejs", "node.js");

        return Word().Matches(plain).Select(match => match.Value.TrimEnd('.')).Where(word => word.Length > 0);
    }

    private static string Singular(string word)
    {
        if (word.Length < 4 || word.IndexOfAny(['.', '#', '+']) >= 0)
        {
            return word;
        }

        if (word.EndsWith("coes", StringComparison.Ordinal) || word.EndsWith("soes", StringComparison.Ordinal))
        {
            return word[..^3] + "ao";
        }

        return word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;
    }

    private static string Root(string word)
    {
        if (word.Length < 4 || word.IndexOfAny(['.', '#', '+']) >= 0)
        {
            return word;
        }

        word = Singular(word);
        foreach (var ending in Endings)
        {
            if (word.Length - ending.Length >= 3 && word.EndsWith(ending, StringComparison.Ordinal))
            {
                return word[..^ending.Length];
            }
        }

        return word.Length >= 4 && word[^1] is 'a' or 'e' or 'o' ? word[..^1] : word;
    }

    /// <summary>Lines "key phrase, other phrase: text to say". The most specific phrase found in the question wins.</summary>
    private static string? ReadyAnswerFor(string section, HashSet<string> asked, bool hasSubject)
    {
        var entries = new List<(string Keys, string Answer)>();
        foreach (var raw in section.Split('\n'))
        {
            var line = raw.Trim().TrimStart('-', '*', ' ');
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                entries.Add((line[..colon], line[(colon + 1)..].Trim()));
            }
            else if (line.Length > 0 && entries.Count > 0)
            {
                entries[^1] = (entries[^1].Keys, (entries[^1].Answer + " " + line).Trim());
            }
        }

        string? best = null;
        var bestLength = 0;
        foreach (var (keys, answer) in entries.Where(entry => entry.Answer.Length > 0))
        {
            foreach (var phrase in keys.Split(','))
            {
                var words = Words(phrase).Where(word => !Grammar.Contains(word)).ToList();
                var wanted = words.Select(Root).Distinct().ToList();

                // A phrase made only of everyday words ("fale sobre você") must not catch a question about a subject.
                if (wanted.Count > bestLength && wanted.All(asked.Contains) && !(hasSubject && words.All(IsEveryday)))
                {
                    best = answer;
                    bestLength = wanted.Count;
                }
            }
        }

        return best;
    }

    private static AnswerMaterial About(List<Block> blocks, List<string> subjects)
    {
        var experiences = new List<(int Position, int Score, string Text)>();
        var listed = new List<string>();
        for (var position = 0; position < blocks.Count; position++)
        {
            var block = blocks[position];
            var told = new List<(int Line, int Matches)>();
            var found = new HashSet<string>();
            for (var i = 0; i < block.Lines.Count; i++)
            {
                var matches = Words(block.Lines[i]).Select(Root).Intersect(subjects).ToList();
                if (matches.Count == 0)
                {
                    continue;
                }

                if (block.OnlyLists(block.Lines[i]))
                {
                    listed.AddRange(Items(block.Lines[i], subjects));
                }
                else
                {
                    told.Add((i, matches.Count));
                    found.UnionWith(matches);
                }
            }

            if (told.Count > 0)
            {
                experiences.Add((position, found.Count, block.Excerpt(told)));
            }
        }

        if (experiences.Count == 0)
        {
            return listed.Count > 0
                ? new AnswerMaterial(MaterialKind.SkillList, string.Join(", ", listed.Distinct(StringComparer.OrdinalIgnoreCase)))
                : AnswerMaterial.Nothing;
        }

        // The best matches first; among equals, the order of the resume, which usually starts with the most recent.
        var chosen = new List<(int Position, string Text)>();
        var length = 0;
        foreach (var experience in experiences.OrderByDescending(e => e.Score).ThenBy(e => e.Position))
        {
            if (chosen.Count > 0 && length + experience.Text.Length > MaxExcerptCharacters)
            {
                continue;
            }

            chosen.Add((experience.Position, experience.Text));
            length += experience.Text.Length;
        }

        return new AnswerMaterial(MaterialKind.Resume, Cut(string.Join('\n', chosen.OrderBy(c => c.Position).Select(c => c.Text))));
    }

    private static string Introduction(List<Block> blocks)
    {
        var text = new StringBuilder();
        // What tells a story: not the name at the top, the section titles or the lists of skills.
        var lines = blocks.Where(block => !block.IsList)
            .SelectMany(block => block.Lines.Where(line =>
                !block.OnlyLists(line) && (Words(line).Count() >= 4 || Year().IsMatch(line))));
        foreach (var line in lines)
        {
            if (text.Length > 0 && text.Length + line.Length >= MaxExcerptCharacters)
            {
                break;
            }

            text.Append(text.Length == 0 ? line : "\n" + line);
        }

        return Cut(text.ToString());
    }

    private static string Cut(string text) => text.Length <= MaxExcerptCharacters ? text : text[..MaxExcerptCharacters];

    private static IEnumerable<string> Items(string line, List<string> subjects)
    {
        var items = Split(SkillsLabel().Replace(line, string.Empty));
        var named = items.Where(item => Words(item).Select(Root).Intersect(subjects).Any()).ToList();
        return named.Count > 0 ? named : [line];
    }

    private static string[] Split(string line) =>
        line.TrimEnd('.').Split([',', ';', '|', '•', '·'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>"Cloud: AWS, Docker, Terraform" or four or more short items, and not a sentence about something done.</summary>
    private static bool IsCommaList(string line)
    {
        var labelled = line.IndexOf(':') is > 0 and <= 40;
        var items = Split(line[(line.IndexOf(':') + 1)..]);
        return !Narrates().IsMatch(line)
            && items.Length >= (labelled ? 3 : 4)
            && items.Average(item => item.Length) <= 22;
    }

    /// <summary>Blank lines and headings separate the blocks. Contact data never leaves the file.</summary>
    private static List<Block> Blocks(string resume)
    {
        var blocks = new List<Block>();
        var lines = new List<string>();
        string? heading = null;

        void Close()
        {
            if (lines.Count > 0)
            {
                var whole = lines.SelectMany(line => line.Length <= LongLineCharacters ? [line] : SentenceEnd().Split(line));
                blocks.Add(new Block(heading is null ? [.. whole] : [heading, .. whole]));
                lines = [];
            }
        }

        foreach (var raw in resume.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                Close();
                heading = line.TrimStart('#', ' ');
            }
            else if (line.Length == 0)
            {
                Close();
            }
            else if (!Contact().IsMatch(line))
            {
                // Text copied from a PDF breaks lines in the middle of a sentence.
                if (char.IsLower(line[0]) && lines.Count > 0 && !Year().IsMatch(line))
                {
                    lines[^1] += " " + line;
                }
                else
                {
                    lines.Add(line);
                }
            }
        }

        Close();
        return blocks;
    }

    private sealed record Block(List<string> Lines)
    {
        /// <summary>Only names, such as a list of skills or one technology per line: nothing that was done.</summary>
        public bool IsList =>
            !Lines.Any(line => Year().IsMatch(line)) && Lines.All(line => IsCommaList(line) || Words(line).Count() <= 3);

        /// <summary>A mention that does not say the participant did anything with it.</summary>
        public bool OnlyLists(string line) => IsList || SkillsLabel().IsMatch(line) || IsCommaList(line);

        /// <summary>
        /// A short block whole. From a long one, the lines that match best, each with the company and the dates it is
        /// under; when the company itself matches, what was done there.
        /// </summary>
        public string Excerpt(List<(int Line, int Matches)> matched)
        {
            if (Lines.Sum(line => line.Length) <= WholeBlockCharacters)
            {
                return string.Join('\n', Lines);
            }

            var best = matched.Max(match => match.Matches);
            var keep = new SortedSet<int>();
            foreach (var (index, _) in matched.Where(match => match.Matches == best))
            {
                // The date above, but not from another section of the resume.
                var dated = !IsDated(index) && IsDated(index + 1) ? index + 1 : Lines.FindLastIndex(index, IsYearLine);
                keep.Add(index);
                if (dated < 0 || dated < Lines.FindLastIndex(index, IsTitle))
                {
                    continue;
                }

                keep.Add(dated);

                // Dates alone on their line: the company is on the one above.
                var header = dated > 0 && Words(Lines[dated]).All(IsPartOfADate) ? dated - 1 : dated;
                keep.Add(header);
                if (index == header || index == dated)
                {
                    for (var i = dated + 1; i < Math.Min(dated + 4, Lines.Count) && !IsDated(i) && !IsDated(i + 1); i++)
                    {
                        keep.Add(i);
                    }
                }
            }

            return string.Join('\n', keep.Select(i => Lines[i]));
        }

        private static bool IsYearLine(string line) => Year().IsMatch(line);

        private static bool IsTitle(string line) => line.Any(char.IsLetter) && !line.Any(char.IsLower) && !IsYearLine(line);

        private static bool IsPartOfADate(string word) => word.All(char.IsDigit) || DateWord().IsMatch(word);

        private bool IsDated(int index) => index < Lines.Count && IsYearLine(Lines[index]);
    }

    [GeneratedRegex(@"[a-z0-9.#+]+")]
    private static partial Regex Word();

    [GeneratedRegex(@"[\p{L}\p{N}.#+]+")]
    private static partial Regex Token();

    // What the participant did or is, in the words the interviewer uses. Applied to the sentence without accents.
    [GeneratedRegex(
        @"\b(voce|ce|vc) (ja|tem (experiencia|contato|familiaridade|vivencia)|conhece|conhecia|usa|usou|usava|"
        + @"trabalha|trabalhou|trabalhava|atua|atuou|atuava|lidera|liderou|desenvolveu|implementou|migrou|criou|montou|"
        + @"fez|teve|passou|participou|esteve|mexeu|mexe)\b"
        + @"|\bja (trabalhou|usou|atuou|liderou|fez|teve|passou|desenvolveu|implementou|migrou|criou|montou|participou|mexeu)\b"
        + @"|\b(sua|suas|seu|seus) (experiencia|experiencias|trajetoria|carreira|formacao|curriculo|historico|passado|bagagem|"
        + @"vivencia|ultimo|ultima|cargo|funcao|conquista|realizacao)\b"
        + @"|\bquanto tempo (voce|ce|vc|de experiencia|de carreira|faz que)\b|\bquantos anos (voce|ce|vc|de experiencia|de carreira)\b"
        + @"|\bonde (voce )?(trabalh|atu)\w*|\bem que empresa\b")]
    private static partial Regex History();

    [GeneratedRegex(
        @"\b(conte|conta|contar|relate|descreva|fale|fala)\b.*\b(situacao|vez|momento|caso)\b(?! de uso)"
        + @"|\b(uma|um) (situacao|vez|momento|caso|exemplo) (em que|quando|de quando)\b|\bja (passou|enfrentou|lidou)\b")]
    private static partial Regex Behavioral();

    [GeneratedRegex(
        @"\b(seu|seus|sua|suas) (defeito|defeitos|qualidade|qualidades|expectativa|expectativas|pretensao)\b"
        + @"|\bpontos? (forte|fortes|fraco|fracos)\b|\bpretensao\b|\bfaixa salarial\b"
        + @"|\bquanto (voce )?(quer|pretende|espera) (ganhar|receber)\b|\bobjetivos? profissionais?\b|\bo que te motiva\b"
        + @"|\b(tem|qual a sua|qual sua) disponibilidade\b"
        + @"|\bpor que (voce )?(saiu|quer sair|esta saindo|mudou|escolheu|quer trabalhar|gostaria de trabalhar|se candidatou)\b")]
    private static partial Regex Personal();

    [GeneratedRegex(@"(\b(dot ?net|ponto net)\b)|((?<![a-z0-9])asp\.net\b)")]
    private static partial Regex DotNet();

    [GeneratedRegex(@"\bc sharp\b")]
    private static partial Regex CSharp();

    [GeneratedRegex(@"\b(19|20)\d{2}\b")]
    private static partial Regex Year();

    [GeneratedRegex("^(jan(eiro)?|fev(ereiro)?|mar(co)?|abr(il)?|mai(o)?|jun(ho)?|jul(ho)?|ago(sto)?|set(embro)?|out(ubro)?|"
        + "nov(embro)?|dez(embro)?|atual(mente)?|presente|momento|ate|desde|a|o|de)$")]
    private static partial Regex DateWord();

    [GeneratedRegex(@"\S+@\S+\.\S+|linkedin\.com|github\.com|https?://|\(?\d{2}\)?\s?9?\d{4}[-\s]?\d{4}")]
    private static partial Regex Contact();

    [GeneratedRegex(@"(?<=[.;!?])\s+")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"^((e|mas|entao) )?(como|por que|porque|qual|quais|quando|onde|quem|quanto|quantos|quantas|o que)\b")]
    private static partial Regex QuestionOpening();

    // A capitalised word in the middle of a sentence, or one shaped like a technology ("RabbitMQ", "AKS", "C#", ".NET").
    [GeneratedRegex(@"(?<=[\p{Ll}\p{Nd},] )\p{Lu}[\p{L}\p{Nd}#+.]+|(?<![\p{L}\p{Nd}])(\p{Lu}\p{Ll}*\p{Lu}[\p{L}\p{Nd}]*|C#|\.NET)")]
    private static partial Regex ProperName();

    // "Desenvolvi...", "Liderei...", "Criação de...": an account of something done, even with many commas.
    [GeneratedRegex(@"^[-*•\s]*\p{L}{3,}(ei|i|ção|mento)\s", RegexOptions.IgnoreCase)]
    private static partial Regex Narrates();

    [GeneratedRegex(@"^[-*•\s]*(habilidades|compet[eê]ncias|conhecimentos|skills|tecnologias principais|idiomas)[^:]{0,30}:", RegexOptions.IgnoreCase)]
    private static partial Regex SkillsLabel();
}
