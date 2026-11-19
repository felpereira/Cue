using Cue.Application;
using Cue.Application.Ports;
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
    private readonly IClock clock;
    private readonly ILogger<SuggestionWorker> logger;
    private Guid lastMeetingId;
    private DateTimeOffset lastRunAt;

    public SuggestionWorker(
        MeetingSession session,
        SuggestionCycle cycle,
        SuggestionInterval interval,
        IClock clock,
        ILogger<SuggestionWorker> logger)
    {
        this.session = session;
        this.cycle = cycle;
        this.interval = interval;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>Runs a cycle only when a full interval has passed since the session start or the last cycle.</summary>
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        if (!session.IsActive || session.Current is not { } meeting)
        {
            return;
        }

        if (meeting.Id != lastMeetingId)
        {
            lastMeetingId = meeting.Id;
            lastRunAt = meeting.StartedAt ?? clock.UtcNow;
        }

        if (clock.UtcNow - lastRunAt < interval.Value)
        {
            return;
        }

        lastRunAt = clock.UtcNow;
        await RunOnceAsync(cancellationToken);
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!session.IsActive || session.Current is not { } meeting)
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, session.SessionToken);
        try
        {
            await cycle.RunAsync(meeting.Id, linked.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Suggestion cycle cancelled because the session is closing.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Suggestion cycle failed; waiting for the next interval.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await TickAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
