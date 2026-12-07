namespace Cue.Application;

/// <summary>The question mode switch. While it is on, the background work stops so the answers get the machine.</summary>
public sealed class QuestionMode
{
    private readonly object gate = new();
    private CancellationTokenSource background = new();

    public bool IsOn { get; private set; }

    public event Action<bool>? Changed;

    /// <summary>Cancelled when the mode turns on. Background work links to it to stop at once.</summary>
    public CancellationToken BackgroundToken
    {
        get
        {
            lock (gate)
            {
                return background.Token;
            }
        }
    }

    public void TurnOn()
    {
        CancellationTokenSource running;
        lock (gate)
        {
            if (IsOn)
            {
                return;
            }

            IsOn = true;
            running = background;
        }

        running.Cancel();
        Changed?.Invoke(true);
    }

    public void TurnOff()
    {
        lock (gate)
        {
            if (!IsOn)
            {
                return;
            }

            IsOn = false;
            background = new CancellationTokenSource();
        }

        Changed?.Invoke(false);
    }
}
