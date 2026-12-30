namespace DiscShelf;

// Zero means uncapped. The dialog remembers choices for this session only.
public sealed record TransferOptions(int SpeedMiB = 12, bool VerifyDownload = true, bool VerifyCopy = true);

// A pause affects one running job, including every subsequent item of its queue.
// No worker or dispatcher thread is blocked while it waits.
public sealed class TransferPause
{
    TaskCompletionSource? resume;
    public bool Paused => Volatile.Read(ref resume) != null;

    public void Pause() => Interlocked.CompareExchange(ref resume,
        new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), null);

    public void Resume() => Interlocked.Exchange(ref resume, null)?.TrySetResult();

    public async ValueTask WaitAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        while (Volatile.Read(ref resume) is { } gate)
        {
            await gate.Task.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
    }
}
