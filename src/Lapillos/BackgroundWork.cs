using System.Collections.Concurrent;

namespace Lapillos;

/// <summary>
/// Writing that carries on when its reader leaves (ADR 0007), so that a restore can stop it and wait for it to end: what is
/// written for the database being replaced must never reach the one put in its place.
/// </summary>
public sealed class BackgroundWork : IDisposable
{
    /// <summary>The longest a restart waits: work that doesn't heed being stopped mustn't keep the server from starting.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<Task, byte> running = [];

    /// <summary>Waits, unless the server is to start again.</summary>
    /// <exception cref="OperationCanceledException">It is.</exception>
    public Task PauseAsync(TimeSpan pause) => Task.Delay(pause, stopping.Token);

    /// <summary>Starts work that nobody waits for. It says itself how it went.</summary>
    /// <exception cref="OperationCanceledException">The server is about to start again, so nothing new begins.</exception>
    public void Run(Func<Task> work)
    {
        stopping.Token.ThrowIfCancellationRequested();
        var task = Task.Run(work, CancellationToken.None);
        running.TryAdd(task, 0);
        task.ContinueWith(done => running.TryRemove(done, out _), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>
    /// A limit on how long the model and the Sources may take, which also ends when the server is to start again. Saving isn't
    /// held to it, so that nothing is saved by halves.
    /// </summary>
    public CancellationTokenSource Within(TimeSpan limit)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        source.CancelAfter(limit);
        return source;
    }

    /// <summary>Whether the server is about to start again, so that what is cut short now failed for no reason of its own.</summary>
    public bool IsStopping => stopping.IsCancellationRequested;

    public void Stop() => stopping.Cancel();

    /// <summary>Waits until all of it has ended, once it was told to stop.</summary>
    public async Task EndedAsync()
    {
        try
        {
            await Task.WhenAll(running.Keys).WaitAsync(LongestWait, CancellationToken.None);
        }
        catch (Exception)
        {
            // It was told to stop, so how it ended doesn't matter, only that it did, or that it was waited for long enough.
        }
    }

    public void Dispose() => stopping.Dispose();
}
