using Cue.Application.Ports;

namespace Cue.Application;

/// <summary>Where the words of the answer come from.</summary>
public enum AnswerSource
{
    /// <summary>The participant wrote it ("## Respostas prontas"): shown as written, no model.</summary>
    Ready,

    /// <summary>The model writes it, as <see cref="AnswerPlan.Style"/> says.</summary>
    Model,

    /// <summary>Nothing is written: only the hint tells what to do, because only the participant knows.</summary>
    Hint,
}

/// <param name="Text">The ready answer, or the lines of the resume that go with the question.</param>
/// <param name="Basis">What the window shows under the answer: where it comes from, or the hint.</param>
public sealed record AnswerPlan(AnswerSource Source, AnswerStyle Style, string Text, string Basis);

/// <summary>
/// Decides, in code, how a question may be answered. The model never decides what is true about the participant: it
/// either repeats the lines of the resume, explains a subject without claiming to have lived it, or does not run.
/// </summary>
public static class AnswerPlanner
{
    public static AnswerPlan Plan(PersonalProfile? profile, string question, AnswerMaterial material)
    {
        switch (material.Kind)
        {
            case MaterialKind.ReadyAnswer:
                return new AnswerPlan(AnswerSource.Ready, AnswerStyle.Generic, material.Text, "Resposta pronta que você escreveu.");
            case MaterialKind.Resume:
                return new AnswerPlan(AnswerSource.Model, AnswerStyle.Resume, material.Text, "Do seu currículo:\n" + material.Text);
        }

        var hasResume = profile is { Resume.Length: > 0 };
        if (!ProfileMatcher.IsAboutMyHistory(question))
        {
            var basis = material.Kind == MaterialKind.SkillList
                ? $"No seu currículo isso só aparece em lista ({material.Text}). A resposta não diz como você usou."
                : hasResume && !ProfileMatcher.IsAboutAConcept(question) ? "Nada sobre isso no seu currículo." : string.Empty;
            return new AnswerPlan(AnswerSource.Model, AnswerStyle.Generic, string.Empty, basis);
        }

        // Only the participant knows how it went. What may be said is a hint of how to tell it, or the subject itself.
        var lack = hasResume ? "Nada sobre isso no seu currículo." : "Sem currículo para isso.";
        if (ProfileMatcher.IsBehavioral(question))
        {
            return Hint($"{lack} Conte um caso real seu em quatro partes: situação, tarefa, ação e resultado.");
        }

        if (ProfileMatcher.IsPersonal(question))
        {
            return Hint($"{lack} Escreva a sua resposta em \"## Respostas prontas\" do currículo e ela aparece aqui, como você escreveu.");
        }

        if (ProfileMatcher.IsIntroduction(question))
        {
            return Hint($"{lack} Apresente-se em três partes: quem você é hoje, o que já fez de mais relevante e o que busca agora.");
        }

        var subjects = ProfileMatcher.SubjectWords(question);
        if (subjects.Count == 0)
        {
            return Hint($"{lack} Conte um caso real seu.");
        }

        var named = string.Join(" e ", subjects);
        var hint = material.Kind == MaterialKind.SkillList
            ? $"No seu currículo isso só aparece em lista ({material.Text}). A resposta explica o assunto: conte um caso real seu com {named}."
            : $"{lack} A resposta explica o assunto: conte um caso real seu com {named}.";
        return new AnswerPlan(AnswerSource.Model, AnswerStyle.Concept, string.Empty, hint);
    }

    private static AnswerPlan Hint(string text) => new(AnswerSource.Hint, AnswerStyle.Generic, string.Empty, text);
}
