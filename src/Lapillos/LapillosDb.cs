using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lapillos;

public class LapillosDb(DbContextOptions<LapillosDb> options) : DbContext(options)
{
    public DbSet<KnowledgeJourney> Journeys => Set<KnowledgeJourney>();

    /// <summary>
    /// Loads the map of a Knowledge Journey, or nothing if it does not exist or belongs to someone else. Text can
    /// be long, so only the Sections of the Concept <paramref name="withTextOf"/> are loaded.
    /// </summary>
    public async Task<KnowledgeJourney?> FindJourneyAsync(Guid id, string ownerId, int? withTextOf = null) =>
        await Journeys
            .Include(j => j.Concepts.OrderBy(c => c.Id))
            .ThenInclude(c => c.Sections.Where(s => EF.Property<int>(s, "ConceptId") == withTextOf).OrderBy(s => s.Position))
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .AsSplitQuery()
            .SingleOrDefaultAsync(j => j.Id == id && j.OwnerId == ownerId);

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<KnowledgeJourney>(journey =>
        {
            journey.HasIndex(j => new { j.OwnerId, j.UpdatedAt });
            journey.HasMany(j => j.Concepts).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.CrossLinks).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.Ignore(j => j.Root);
        });
        model.Entity<Concept>(concept =>
        {
            concept.ToTable("Concepts");
            concept.HasOne(c => c.Parent).WithMany().HasForeignKey("ParentId").OnDelete(DeleteBehavior.Cascade);
            concept.HasMany(c => c.Sections).WithOne().HasForeignKey("ConceptId").IsRequired();
            concept.Ignore(c => c.Status);
            concept.HasIndex("JourneyId", nameof(Concept.NameKey)).IsUnique()
                .HasFilter("ExploredAt IS NOT NULL").HasDatabaseName("IX_Concepts_ExploredOnce");
            concept.HasIndex("JourneyId").IsUnique()
                .HasFilter("ParentId IS NULL").HasDatabaseName("IX_Concepts_OneRoot");
        });
        model.Entity<Section>(section =>
        {
            section.ToTable("Sections");
            section.HasIndex("ConceptId", nameof(Section.Position)).IsUnique();
        });
        model.Entity<CrossLink>(link =>
        {
            link.ToTable("CrossLinks");
            link.HasOne(l => l.From).WithMany().HasForeignKey("FromId").IsRequired();
            link.HasOne(l => l.To).WithMany().HasForeignKey("ToId").IsRequired();
            link.HasIndex("FromId", "ToId").IsUnique();
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder conventions) =>
        conventions.Properties<DateTime>().HaveConversion<UtcConverter>();

    /// <summary>SQLite keeps no time zone, so dates read back would otherwise not be known to be UTC.</summary>
    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        d => d, d => DateTime.SpecifyKind(d, DateTimeKind.Utc));
}
