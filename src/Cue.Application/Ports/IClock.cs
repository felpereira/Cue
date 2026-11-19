namespace Cue.Application.Ports;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
