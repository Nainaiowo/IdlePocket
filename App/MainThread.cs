using System.Collections.Concurrent;

namespace IdlePocket;

// Lets work continue on the game's main thread after waiting for something. Penumbra and the interface need that.
internal sealed class MainThread : SynchronizationContext
{
    readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> queue = new();
    readonly CancellationTokenSource stopped = new();

    public override void Post(SendOrPostCallback work, object? state) => queue.Enqueue((work, state));

    internal void Run(Action action)
    {
        var before = Current;
        SetSynchronizationContext(this);
        try { action(); }
        finally { SetSynchronizationContext(before); }
    }

    internal void Tick() => Run(() => { for (int n = queue.Count; n > 0 && queue.TryDequeue(out var next); n--) next.Work(next.State); });

    // For background work that needs one step done on the main thread.
    internal async Task Call(Func<Task> step)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async _ =>
        {
            try { await step(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        }, null);
        try { await done.Task.WaitAsync(stopped.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw new InvalidOperationException("Idle Pocket was closed before this finished."); }
    }

    internal void Stop() => stopped.Cancel();
}
