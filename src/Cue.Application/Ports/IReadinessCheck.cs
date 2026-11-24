namespace Cue.Application.Ports;

/// <summary>One thing that must be working before a capture starts.</summary>
public interface IReadinessCheck
{
    /// <summary>Returns the problems found, in Portuguese. An empty list means this check passed.</summary>
    Task<IReadOnlyList<string>> CheckAsync(CancellationToken cancellationToken);
}
