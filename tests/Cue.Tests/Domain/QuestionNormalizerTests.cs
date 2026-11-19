using Cue.Domain;

namespace Cue.Tests.Domain;

public class QuestionNormalizerTests
{
    [Fact]
    public void IgnoresCaseAndPunctuation()
    {
        var first = QuestionNormalizer.Normalize("O que são verticalizadas?");
        var second = QuestionNormalizer.Normalize("  o QUE são,   verticalizadas!! ");

        Assert.Equal(first, second);
        Assert.Equal("o que são verticalizadas", first);
    }

    [Fact]
    public void KeepsAccentsSoDifferentWordsStayDifferent()
    {
        Assert.NotEqual(
            QuestionNormalizer.Normalize("Quem é o responsável?"),
            QuestionNormalizer.Normalize("Quem e o responsavel?"));
    }
}
