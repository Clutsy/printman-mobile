namespace Printman.Services;

/// <summary>
/// Decides how often the spooler observer sweeps the print queue.
/// Sweeping fast while jobs exist keeps the live queue responsive, and backing off
/// when the queue is empty keeps idle CPU near zero.
/// </summary>
public static class QueuePollPolicy
{
    public static readonly TimeSpan ActiveInterval = TimeSpan.FromMilliseconds(1500);
    public static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(5);

    public static TimeSpan NextDelay(int activeJobCount) =>
        activeJobCount > 0 ? ActiveInterval : IdleInterval;
}
