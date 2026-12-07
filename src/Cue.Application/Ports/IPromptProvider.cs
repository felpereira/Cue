namespace Cue.Application.Ports;

public enum PromptKind
{
    Questions,
    Summary,
    PartialNotes,
    Improvement,
    Answer,
}

public interface IPromptProvider
{
    /// <summary>Returns the current prompt text. Called at each use, so an edit applies from the next call on.</summary>
    string Get(PromptKind kind);
}
