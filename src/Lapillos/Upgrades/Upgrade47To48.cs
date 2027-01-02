using Microsoft.Data.Sqlite;

namespace Lapillos;

/// <summary>
/// Nothing in a journey is marked personal any more (ADR 0045): the marks go, and what had them stays, as the rest of the
/// journey. Agents may read all a journey holds from now on, so a token stays only where it did so before: one that
/// included personal text, of an admin, who may use every Source. Its Person makes the others again. Whether a Hop's check
/// quotes a Source of somebody's own is kept, as nothing else says it of a folder on the server's disk.
/// </summary>
public sealed class Upgrade47To48 : DatabaseStep
{
    public override int From => 47;

    public override async Task RunAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await ExecuteAsync(connection, transaction, """
            DELETE FROM "AgentTokens"
            WHERE "IncludesPersonal" = 0 OR "PersonId" NOT IN (SELECT "Id" FROM "People" WHERE "Role" = 'Admin');
            UPDATE "Asks" SET "TokenId" = NULL WHERE "TokenId" NOT IN (SELECT "Id" FROM "AgentTokens");
            UPDATE "ModelCalls" SET "AgentTokenId" = NULL WHERE "AgentTokenId" NOT IN (SELECT "Id" FROM "AgentTokens");
            UPDATE "Concepts" SET "HopEvidence" = json_remove(json_set("HopEvidence", '$.ownSource', json(iif(
                json_extract("HopEvidence", '$.personal') = 1 AND json_extract("HopEvidence", '$.sourceId') IN ('zotero', 'plex', 'git', 'documents'),
                'true', 'false'))), '$.personal') WHERE "HopEvidence" IS NOT NULL;
            UPDATE "Bridges" SET "ClosingEvidence" = json_remove(json_set("ClosingEvidence", '$.ownSource', json(iif(
                json_extract("ClosingEvidence", '$.personal') = 1 AND json_extract("ClosingEvidence", '$.sourceId') IN ('zotero', 'plex', 'git', 'documents'),
                'true', 'false'))), '$.personal') WHERE "ClosingEvidence" IS NOT NULL;
            """, ct);
        await MigrateAsync(connection, transaction, "Version48", ct);
    }
}
