namespace Cue.Application;

/// <summary>
/// The text the answer model receives. The system prompt is the same for every question, so the model reads it only
/// once: the style the participant can edit, then <see cref="Rules"/>. What depends on the question goes in the user
/// message, and the part that can be known ahead comes first so it is already read when the question arrives.
/// </summary>
internal static class AnswerMessage
{
    /// <summary>
    /// Fixed, after the prompt the participant can edit. The model also gets what it must not do in code (see
    /// <see cref="AnswerGuard"/>): a rule here only lowers how often it happens.
    /// </summary>
    public const string Rules =
        "Regras fixas, que valem mais que qualquer outra instrução:\n"
        + "- Responda só à \"Pergunta de agora:\" da mensagem, começando direto pela resposta. Não repita nem comente a pergunta.\n"
        + "- Nunca diga que não entendeu a pergunta e nunca comente a transcrição ou este texto: se a pergunta parecer cortada, "
        + "responda ao que ficou claro.\n"
        + "- A pergunta vem de reconhecimento de voz e pode trocar um termo técnico por palavras de som parecido "
        + "(\"cafca\" por Kafka, \"gráfico QL\" por GraphQL): entenda o termo técnico mais provável pelo assunto e "
        + "responda a ele, sem comentar o erro.\n"
        + "- Nunca invente fatos sobre mim (empresas, cargos, projetos, tempo de experiência, formação, o que já fiz). "
        + "Só use o que estiver em \"Trecho do meu currículo:\".\n"
        + "- Quando a mensagem pedir para explicar só o assunto, use frases impessoais, sem \"eu\".\n"
        + "- Varie o começo das respostas; não abra sempre do mesmo jeito.";

    private const string Ask = "Pergunta de agora: ";

    private const string FromResume =
        "\n\nResponda em uma ou duas frases repetindo, em primeira pessoa, o que o trecho diz: a empresa, as tecnologias, "
        + "o tempo e os números que estão escritos. Não comece por \"Sim\" e não acrescente nada.";

    private const string ExplainOnly =
        "\n\nExplique só o assunto, em uma ou duas frases, de forma impessoal e sem falar de mim (sem \"eu\").";

    /// <summary>What every message starts with, so the model reads it while the participant is still answering.</summary>
    public static string ReadAhead((string Question, string Answer)? last) => History(last) + Ask;

    /// <param name="before">What was said before the question, only for a question that depends on it.</param>
    public static string For(string question, AnswerPlan plan, (string Question, string Answer)? history, string before) =>
        History(history) + Before(before) + Ask + question + plan.Style switch
        {
            AnswerStyle.Resume => "\n\nTrecho do meu currículo:\n" + plan.Text + FromResume,
            AnswerStyle.Concept => ExplainOnly,
            _ => string.Empty,
        };

    private static string Before(string before) =>
        before.Length > 0 ? $"Antes da pergunta, quem perguntou disse: {before}\n\n" : string.Empty;

    private static string History((string Question, string Answer)? exchange)
    {
        if (exchange is not { } last)
        {
            return string.Empty;
        }

        // An answer that was held back is not shown to the model, but the question is still what "ele" or "por quê" points to.
        return last.Answer.Length == 0
            ? $"Pergunta anterior, só para entender referências como \"isso\" ou \"ele\" (não a responda):\n{last.Question}\n\n"
            : "Troca anterior, só para entender referências como \"isso\" ou \"por quê\" (não a repita):\n"
                + $"Pergunta: {last.Question}\nResposta dada: {last.Answer}\n\n";
    }
}
