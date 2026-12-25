namespace Lapillos.Tests;

public sealed class BackgroundWorkTests
{
    [Fact]
    public async Task Told_to_stop_it_ends_what_is_under_way_and_begins_nothing_new()
    {
        using var work = new BackgroundWork();
        var began = new TaskCompletionSource();
        bool ended = false;
        work.Run(async () =>
        {
            using var limit = work.Within(TimeSpan.FromMinutes(3));
            began.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, limit.Token);
            }
            finally
            {
                // What is being saved is saved to the end.
                await Task.Delay(50, CancellationToken.None);
                ended = true;
            }
        });
        await began.Task;

        work.Stop();
        await work.EndedAsync();

        Assert.True(ended);
        Assert.Throws<OperationCanceledException>(() => work.Run(() => Task.CompletedTask));
    }
}
