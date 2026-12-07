using Cue.Application.Ports;

namespace Cue.Application;

/// <summary>The built-in prompts, used when no editable file supplies one.</summary>
public static class PromptDefaults
{
    private const string Questions =
        "Você acompanha uma reunião em andamento. Leia o trecho da transcrição e sugira até 3 perguntas " +
        "pertinentes que o participante poderia fazer agora, apenas nestas categorias: " +
        "jargão não explicado, premissa oculta e decisão sem responsável. " +
        "Escreva as perguntas em português do Brasil, curtas e diretas. " +
        "Responda somente com JSON no formato {\"perguntas\":[\"...\"]}. " +
        "Se nada for pertinente, responda {\"perguntas\":[]}.";

    private const string Summary =
        "Você resume reuniões em português do Brasil. Com base no material, responda somente com JSON no formato " +
        "{\"contexto\":\"...\",\"decisoes\":\"...\",\"acoes\":\"...\",\"duvidas_em_aberto\":\"...\",\"termos_explicados\":\"...\"}. " +
        "Cada valor é texto em Markdown (tópicos com '-'). Use \"-\" quando não houver conteúdo.";

    private const string PartialNotes =
        "Extraia notas objetivas, em português, deste trecho de reunião: contexto, decisões, ações com responsável, " +
        "dúvidas em aberto e termos técnicos explicados. Responda só com as notas, em tópicos.";

    private const string Improvement =
        "Você corrige transcrições automáticas de reuniões, em português do Brasil. Corrija ortografia, pontuação, " +
        "concordância e palavras reconhecidas errado, sem acrescentar, remover nem resumir informações. " +
        "Quando houver falas de contexto (anterior e seguinte), use-as só para entender o assunto e os termos; " +
        "corrija apenas a fala indicada. Responda somente com o texto corrigido, sem aspas e sem comentários.";

    // Only the style: what may be said about the participant depends on the question and goes with it (AnswerMessage).
    private const string Answer =
        "Você ajuda uma pessoa a responder, em português do Brasil, o que acabaram de perguntar a ela em uma conversa " +
        "ao vivo. Escreva só a fala pronta para ela ler em voz alta, em primeira pessoa e sem aspas. No máximo 3 frases " +
        "curtas, até 60 palavras no total, e a primeira já responde. Sem saudação, sem repetir a pergunta, sem listas e " +
        "sem Markdown.\n" +
        "A pergunta vem de transcrição automática e pode ter erros: responda à intenção mais provável e nunca comente " +
        "a pergunta nem a transcrição.";

    public static string For(PromptKind kind) => kind switch
    {
        PromptKind.Questions => Questions,
        PromptKind.Summary => Summary,
        PromptKind.PartialNotes => PartialNotes,
        PromptKind.Improvement => Improvement,
        PromptKind.Answer => Answer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
