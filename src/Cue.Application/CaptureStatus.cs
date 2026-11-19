using Cue.Domain;

namespace Cue.Application;

public enum CaptureState
{
    Stopped,
    Capturing,
    ModelMissing,
}

/// <summary>What the live window shows on its status line.</summary>
public sealed record CaptureStatus(
    CaptureState State,
    IReadOnlySet<AudioSource> ActiveSources,
    IReadOnlySet<AudioSource> FailedSources,
    string? Warning,
    DateTimeOffset? MeetingStartedAt)
{
    private static readonly IReadOnlySet<AudioSource> NoSources = new HashSet<AudioSource>();

    public static CaptureStatus Stopped { get; } = new(CaptureState.Stopped, NoSources, NoSources, null, null);

    public static CaptureStatus ModelMissing { get; } = new(CaptureState.ModelMissing, NoSources, NoSources, null, null);
}
