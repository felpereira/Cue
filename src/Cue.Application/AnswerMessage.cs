namespace Cue.Application;

/// <summary>
/// The user message of an answer. The system prompt is the same for every question, so the model reads it only once;
/// what depends on the question goes here, and the part that can be known ahead comes first.
/// </summary>
internal static class AnswerMessage
{
    // The fixed openings are deliberate: a small local model claims experience it was told not to invent, but it
    // follows a sentence that is already started. With a resume excerpt these rules must be absent, or they win.
    private const string NothingKnown =
        "Você não sabe nada sobre o meu passado. Por isso:\n"
        + "- Pergunta de conceito (o que é, qual a diferença, como funciona): explique de forma correta e direta.\n"
        + "- Se perguntarem se eu já trabalhei com algo ou se conheço algo: responda em exatamente duas frases, a primeira "
        + "começando por \"Sobre X, o ponto principal é que\" (X é o assunto perguntado) e a segunda por \"Eu o usaria para\".\n"
        + "- Se pedirem uma situação ou experiência: diga como se costuma agir, em primeira pessoa e no presente, sem "
        + "narrar um caso.\n\n";

    private const string FromResume =
        "\n\nResponda em uma ou duas frases repetindo, em primeira pessoa, o que o trecho diz: a empresa, as tecnologias, "
        + "o tempo e os números que estão escritos. Não comece por \"Sim\" e não acrescente nada.";

    public static string ReadAhead((string Question, string Answer)? last) => NothingKnown + History(last);

    public static string For(string question, AnswerMaterial material, (string Question, string Answer)? history) =>
        material.Kind == MaterialKind.Resume
            ? History(history) + "Pergunta de agora: " + question + "\n\nTrecho do meu currículo:\n" + material.Text + FromResume
            : NothingKnown + History(history) + "Pergunta de agora: " + question;

    private static string History((string Question, string Answer)? exchange) => exchange is { } last
        ? "Troca anterior, só para entender referências como \"isso\" ou \"por quê\" (não a repita):\n"
            + $"Pergunta: {last.Question}\nResposta dada: {last.Answer}\n\n"
        : string.Empty;
}
