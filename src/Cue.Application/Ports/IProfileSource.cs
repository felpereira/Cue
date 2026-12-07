namespace Cue.Application.Ports;

/// <summary>What the participant wrote about themselves: the two sections as they are in the file.</summary>
public sealed record PersonalProfile(string ReadyAnswers, string Resume);

public interface IProfileSource
{
    /// <summary>Read at each question, so an edit applies at once. Null when there is nothing written.</summary>
    PersonalProfile? Read();
}
