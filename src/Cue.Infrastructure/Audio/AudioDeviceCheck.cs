using Cue.Application.Ports;

namespace Cue.Infrastructure.Audio;

/// <summary>Both audio origins must exist before a capture starts: the chosen microphone and the system output.</summary>
public sealed class AudioDeviceCheck : IReadinessCheck
{
    private readonly MicrophoneSettings settings;

    public AudioDeviceCheck(MicrophoneSettings settings) => this.settings = settings;

    public Task<IReadOnlyList<string>> CheckAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> problems = new[]
            {
                AudioDevices.CheckMicrophone(settings.DeviceId),
                AudioDevices.CheckSystemAudio(),
            }
            .OfType<string>()
            .ToList();
        return Task.FromResult(problems);
    }
}
