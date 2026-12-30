using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public enum FeatureAvailability
{
    Disabled,
    AdminsOnly,
    Everyone,
}

public sealed class RuntimeSettings
{
    public int Id { get; set; }
    public FeatureAvailability BridgeChecks { get; set; }
    public Guid ChangedBy { get; set; }
    public DateTime ChangedAt { get; set; }

    public static async Task<SourceGrant?> BridgeGrantAsync(LapillosDb db, Guid personId, SourceAccess access)
    {
        var availability = await db.Set<RuntimeSettings>().Select(s => s.BridgeChecks).SingleOrDefaultAsync();
        if (availability == FeatureAvailability.Disabled)
        {
            return null;
        }

        bool admin = await db.People.AnyAsync(p => p.Id == personId && p.Role == PersonRole.Admin);
        return admin ? SourceGrant.Everything : availability == FeatureAvailability.Everyone ? access.For(null) : null;
    }
}

public static class RuntimeSettingsEndpoints
{
    public record Change([property: JsonConverter(typeof(CamelCaseEnum<FeatureAvailability>))] FeatureAvailability? BridgeChecks);

    private static async Task<IResult> ReadAsync(LapillosDb db, CancellationToken ct)
    {
        var settings = await db.Set<RuntimeSettings>().AsNoTracking().SingleOrDefaultAsync(ct);
        string? name = settings is null ? null : await db.People.Where(p => p.Id == settings.ChangedBy).Select(p => p.Name).SingleOrDefaultAsync(ct);
        return Results.Json(new
        {
            bridgeChecks = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName((settings?.BridgeChecks ?? FeatureAvailability.Disabled).ToString()),
            changedAt = settings?.ChangedAt,
            changedBy = name,
        });
    }

    public static void MapRuntimeSettings(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin").AdminOnly();
        admin.MapGet("settings", ReadAsync);
        admin.MapPut("settings", async (Change change, CurrentPerson me, LapillosDb db, CancellationToken ct) =>
        {
            if (change.BridgeChecks is not { } availability || !Enum.IsDefined(availability))
            {
                return Results.BadRequest();
            }

            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "RuntimeSettings" ("Id", "BridgeChecks", "ChangedBy", "ChangedAt")
                VALUES (1, {availability.ToString()}, {me.Id}, {DateTime.UtcNow})
                ON CONFLICT ("Id") DO UPDATE SET "BridgeChecks" = excluded."BridgeChecks",
                    "ChangedBy" = excluded."ChangedBy", "ChangedAt" = excluded."ChangedAt"
                """, ct);
            return await ReadAsync(db, ct);
        });
    }
}
