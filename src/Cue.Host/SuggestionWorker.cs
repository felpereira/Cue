using Cue.Application;
using Cue.Domain;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cue.Host;

/// <summary>Ticks every suggestion interval and runs one cycle while a session is active.</summary>
public sealed class SuggestionWorker : BackgroundService
{
    private readonly MeetingSession session;
    private readonly SuggestionCycle cycle;
    private readonly SuggestionInterval interval;
    private readonly ILogger<SuggestionWorker> logger;

    public SuggestionWorker(
        MeetingSession session,
        SuggestionCycle cycle,
        SuggestionInterval interval,
        ILogger<SuggestionWorker> logger)
    {
        this.session = session;
        this.cycle = cycle;
        this.interval = interval;
        this.logger = logger;
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!session.IsActive || session.Current is not { } meeting)
        {
            return;
        }

        try
        {
            await cycle.RunAsync(meeting.Id, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Suggestion cycle failed; waiting for the next interval.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval.Value);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
