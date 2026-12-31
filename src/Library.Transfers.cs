namespace DiscShelf;

// Zero means uncapped. Each transfer gets its own snapshot of these preferences.
public sealed record TransferOptions(int SpeedMiB = 0, bool VerifyDownload = true, bool VerifyCopy = true);

// A pause affects one running job, including every subsequent item of its queue.
// No worker or dispatcher thread is blocked while it waits.
public sealed class TransferPause
{
    TaskCompletionSource? resume;
    public bool Paused => Volatile.Read(ref resume) != null;

    public void Pause() => Interlocked.CompareExchange(ref resume,
        new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), null);

    public void Resume() => Interlocked.Exchange(ref resume, null)?.TrySetResult();

    // Exclude time spent at the pause gate from the step's speed and ETA.
    // Parallel range workers manage their shared stopwatch under a lock.
    public async ValueTask WaitAsync(CancellationToken ct, System.Diagnostics.Stopwatch? activeTime = null)
    {
        ct.ThrowIfCancellationRequested();
        while (Volatile.Read(ref resume) is { } gate)
        {
            activeTime?.Stop();
            await gate.Task.WaitAsync(ct).ConfigureAwait(false);
            activeTime?.Start();
            ct.ThrowIfCancellationRequested();
        }
    }
}
