using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Lapillos.Tests;

/// <summary>
/// Hears every command, saving included, as a server sends it to its database, so that a test can count
/// them, hold one back or make one fail.
/// </summary>
public sealed class DatabaseHook : DbCommandInterceptor
{
    /// <summary>Called before each command is sent.</summary>
    public Action<DbCommand>? Before { get; set; }

    /// <summary>Waited for after each command that answers rows.</summary>
    public Func<DbCommand, Task>? After { get; set; }

    /// <summary>Puts it in a server's services.</summary>
    public void In(IServiceCollection services) => services.ConfigureDbContext<LapillosDb>(o => o.AddInterceptors(this));

    /// <summary>From now on, the save of the <paramref name="nth"/> Asset fails, as if the disk were full.</summary>
    public void FailAsset(int nth)
    {
        int left = nth;
        Before = command =>
        {
            if (command.CommandText.Contains("INSERT INTO \"JourneyAssets\"", StringComparison.Ordinal) && Interlocked.Decrement(ref left) == 0)
            {
                throw new IOException("The disk is full.");
            }
        };
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Before?.Invoke(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Before?.Invoke(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        if (After is { } after)
        {
            await after(command);
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }
}
