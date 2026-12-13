using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lapillos;

public class LapillosDb(DbContextOptions<LapillosDb> options) : DbContext(options)
{
    public DbSet<KnowledgeJourney> Journeys => Set<KnowledgeJourney>();

    public DbSet<ModelCall> ModelCalls => Set<ModelCall>();

    /// <summary>
    /// Loads the map of a Knowledge Journey, or nothing if it does not exist or belongs to someone else. Text can
    /// be long, so only the Sections of the Concept <paramref name="withTextOf"/> are loaded, with its earlier text, and
    /// those that lead to it. Of the Visits, only the latest is.
    /// </summary>
    public async Task<KnowledgeJourney?> FindJourneyAsync(Guid id, string ownerId, int? withTextOf = null) =>
        await Journeys
            .Include(j => j.Concepts.OrderBy(c => c.Id))
            .ThenInclude(c => c.Sections
                .Where(s => EF.Property<int?>(s, "ConceptId") == withTextOf || EF.Property<int?>(s, "TopicId") == withTextOf
                    || s.Highlights.Any(h => EF.Property<int>(h, "TopicId") == withTextOf))
                .OrderBy(s => s.Position))
            .ThenInclude(s => s.Highlights.OrderBy(h => h.Id))
            .Include(j => j.Concepts)
            .ThenInclude(c => c.EarlierSections
                .Where(s => EF.Property<int?>(s, "EarlierConceptId") == withTextOf || EF.Property<int?>(s, "TopicId") == withTextOf
                    || s.Highlights.Any(h => EF.Property<int>(h, "TopicId") == withTextOf))
                .OrderBy(s => s.Version).ThenBy(s => s.Position))
            .ThenInclude(s => s.Highlights.OrderBy(h => h.Id))
            .Include(j => j.Visits.OrderByDescending(v => v.Id).Take(1))
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .AsSplitQuery()
            .SingleOrDefaultAsync(j => j.Id == id && j.OwnerId == ownerId);

    /// <summary>
    /// Brings a Concept's row in the ConceptSearch table up to date with its name, summary and text. Only explored
    /// Concepts can be found. Needs the Concept's Sections loaded, and belongs in the transaction that changed it.
    /// </summary>
    public async Task IndexAsync(Concept concept)
    {
        await Database.ExecuteSqlAsync($"DELETE FROM ConceptSearch WHERE rowid = {concept.Id}");
        if (concept.ExploredAt is null) return;
        var body = CitationFilter.Strip(string.Join("\n\n", concept.Sections.OrderBy(s => s.Position).Select(s => s.Text)));
        await Database.ExecuteSqlAsync(
            $"INSERT INTO ConceptSearch (rowid, Name, Summary, Body) VALUES ({concept.Id}, {concept.Name}, {concept.Summary}, {body})");
    }

    /// <summary>Takes Concepts out of search. Deleting a Concept does not do this by itself.</summary>
    public Task RemoveFromSearchAsync(IEnumerable<int> conceptIds) =>
        Database.ExecuteSqlAsync(
            $"DELETE FROM ConceptSearch WHERE rowid IN (SELECT value FROM json_each({JsonSerializer.Serialize(conceptIds)}))");

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<KnowledgeJourney>(journey =>
        {
            journey.HasIndex(j => new { j.OwnerId, j.UpdatedAt });
            journey.HasMany(j => j.Concepts).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.CrossLinks).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.Visits).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.Property(j => j.Subject).HasConversion<string>();
            journey.Ignore(j => j.Root);
        });
        model.Entity<Concept>(concept =>
        {
            concept.ToTable("Concepts");
            concept.HasOne(c => c.Parent).WithMany().HasForeignKey("ParentId").OnDelete(DeleteBehavior.Cascade);
            // A Section belongs to its Concept's text now, or to an earlier Version of it, and moves between the two.
            concept.HasMany(c => c.Sections).WithOne().HasForeignKey("ConceptId").OnDelete(DeleteBehavior.Cascade);
            concept.HasMany(c => c.EarlierSections).WithOne().HasForeignKey("EarlierConceptId").OnDelete(DeleteBehavior.Cascade);
            concept.Property(c => c.Origin).HasConversion<string>();
            concept.Property(c => c.Reader).HasMaxLength(Readers.MaxName);
            concept.Property(c => c.AnchorSourceId).HasMaxLength(40);
            concept.Property(c => c.AnchorKey).HasMaxLength(1_000);
            concept.Ignore(c => c.Anchor);
            concept.Ignore(c => c.Status);
            concept.HasIndex("JourneyId", nameof(Concept.NameKey)).IsUnique()
                .HasFilter("ExploredAt IS NOT NULL").HasDatabaseName("IX_Concepts_ExploredOnce");
            concept.HasIndex("JourneyId").IsUnique()
                .HasFilter("ParentId IS NULL").HasDatabaseName("IX_Concepts_OneRoot");
        });
        model.Entity<Section>(section =>
        {
            section.ToTable("Sections", t => t.HasCheckConstraint(
                "CK_Sections_OneText", "(ConceptId IS NULL) <> (EarlierConceptId IS NULL)"));
            section.HasIndex("ConceptId", nameof(Section.Position)).IsUnique();
            section.HasIndex("EarlierConceptId", nameof(Section.Version), nameof(Section.Position)).IsUnique();
            // What each Source gave it, one row a Source.
            section.OwnsMany(s => s.Sources, source =>
            {
                source.ToTable("SectionSources");
                source.WithOwner().HasForeignKey("SectionId");
                source.HasKey("SectionId", nameof(SectionSource.SourceId));
                source.Property(u => u.SourceId).HasMaxLength(40);
                source.Property(u => u.Use).HasConversion<string>();
            });
            section.HasOne(s => s.Topic).WithMany().HasForeignKey("TopicId").OnDelete(DeleteBehavior.SetNull);
            section.HasMany(s => s.Highlights).WithOne().HasForeignKey("SectionId").IsRequired();
            section.HasMany(s => s.Passages).WithOne().HasForeignKey("SectionId").IsRequired();
            section.OwnsOne(s => s.Asset, asset => asset.Property(a => a.SourceId).HasMaxLength(40));
        });
        model.Entity<Highlight>(highlight =>
        {
            highlight.ToTable("Highlights");
            highlight.HasOne(h => h.Topic).WithMany().HasForeignKey("TopicId").IsRequired();
        });
        model.Entity<Visit>(visit =>
        {
            visit.ToTable("Visits");
            visit.HasOne(v => v.Concept).WithMany().HasForeignKey("ConceptId").IsRequired();
        });
        model.Entity<Passage>(passage =>
        {
            passage.ToTable("Passages");
            passage.HasIndex("SectionId", nameof(Passage.Number)).IsUnique();
            passage.Property(p => p.SourceId).HasMaxLength(40);
            passage.Property(p => p.Presentation).HasConversion<string>();
        });
        model.Entity<ModelCall>(call =>
        {
            call.ToTable("ModelCalls");
            call.Property(c => c.Kind).HasConversion<string>();
            // Kept when what it was for is deleted, so that the totals still count what was spent.
            call.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(c => c.JourneyId).OnDelete(DeleteBehavior.SetNull);
            call.HasOne<Concept>().WithMany().HasForeignKey(c => c.ConceptId).OnDelete(DeleteBehavior.SetNull);
            call.HasIndex(c => c.At);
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
