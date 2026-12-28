using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// The step from version 37 of the database to 38, which keeps each Person's Chat about a whole journey: a Chat may be at
/// no Concept, a reply keeps the topics it suggested and how many it was written without, and a Loose topic the reply it
/// was kept from. It uses the SQL EF Core writes for the migration <c>Version38</c>, which makes the tables of Chats and
/// Loose topics again, each with its rows. Every Chat stays at its Concept, and no earlier Loose topic knows its reply.
/// </summary>
public sealed class Upgrade37To38 : DatabaseStep
{
    public override int From => 37;

    public override Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct) =>
        MigrateAsync(connection, transaction, "Version38", ct);
}
