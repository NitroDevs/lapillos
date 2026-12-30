using System.Text.Json;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Lapillos;

public class LapillosDb(DbContextOptions<LapillosDb> options) : DbContext(options)
{
    /// <summary>
    /// Runs queries that all read the database as it is at the first of them, so that a change saved meanwhile can't show in
    /// one and not another. It only reads, and keeps no writer waiting.
    /// </summary>
    public async Task<T> ReadTogetherAsync<T>(Func<Task<T>> read, CancellationToken ct)
    {
        await Database.OpenConnectionAsync(ct);
        try
        {
            await using var snapshot = ((SqliteConnection)Database.GetDbConnection()).BeginTransaction(deferred: true);
            await Database.UseTransactionAsync(snapshot, ct);
            try
            {
                return await read();
            }
            finally
            {
                await Database.UseTransactionAsync(null, CancellationToken.None);
            }
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    public DbSet<KnowledgeJourney> Journeys => Set<KnowledgeJourney>();

    public DbSet<JourneyPlan> Plans => Set<JourneyPlan>();

    public DbSet<ModelCall> ModelCalls => Set<ModelCall>();
    public DbSet<Passkey> Passkeys => Set<Passkey>();

    public DbSet<Person> People => Set<Person>();

    public DbSet<Invite> Invites => Set<Invite>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<SignInLink> SignInLinks => Set<SignInLink>();

    public DbSet<Chat> Chats => Set<Chat>();

    public DbSet<JourneyLink> JourneyLinks => Set<JourneyLink>();

    public DbSet<AgentToken> AgentTokens => Set<AgentToken>();
    public DbSet<Ask> Asks => Set<Ask>();

    public DbSet<JourneyAsset> Assets => Set<JourneyAsset>();

    /// <summary>
    /// Loads the map of a Knowledge Journey, or nothing if it does not exist or the Person may not
    /// <paramref name="need"/> it. Text can be long, so only the Sections of the Concept <paramref name="withTextOf"/> are
    /// loaded, with its earlier text, and those that lead to it. Of the Visits, only the Person's latest is, and of where
    /// reading stopped, only theirs.
    /// </summary>
    public async Task<KnowledgeJourney?> FindJourneyAsync(
        Guid id, Guid personId, int? withTextOf = null, JourneyAccess need = JourneyAccess.Read) =>
        await Journeys.Allowing(personId, need)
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
            .Include(j => j.Concepts)
            .ThenInclude(c => c.Pages.OrderBy(p => p.Id))
            .Include(j => j.Concepts)
            .ThenInclude(c => c.Events)
            .Include(j => j.Visits.Where(v => v.PersonId == personId).OrderByDescending(v => v.Id).Take(1))
            .Include(j => j.Readings.Where(r => r.PersonId == personId))
            .Include(j => j.CrossLinks.OrderBy(l => l.Id))
            .Include(j => j.LooseTopics.OrderBy(l => l.CreatedAt))
            .Include(j => j.Bridges.OrderBy(b => b.CreatedAt))
            .AsSplitQuery()
            .SingleOrDefaultAsync(j => j.Id == id);

    /// <summary>
    /// Brings a Concept's row in the ConceptSearch table up to date with its name, summary and text. Only explored
    /// Concepts can be found. Needs the Concept's Sections loaded, and belongs in the transaction that changed it.
    /// </summary>
    public async Task IndexAsync(Concept concept)
    {
        await Database.ExecuteSqlAsync($"DELETE FROM ConceptSearch WHERE rowid = {concept.Id}");
        if (concept.ExploredAt is null)
        {
            return;
        }

        string body = CitationFilter.Strip(string.Join("\n\n", concept.Sections.OrderBy(s => s.Position).Select(s => s.Text)));
        await Database.ExecuteSqlAsync(
            $"""
            INSERT INTO ConceptSearch (rowid, Name, OtherNames, Summary, Body)
            VALUES ({concept.Id}, {concept.Name}, {string.Join(OtherNamesBetween, concept.OtherNames)}, {concept.Summary}, {body})
            """);
    }

    /// <summary>What comes between a Concept's other names in search, so that each can be told apart again.</summary>
    public const string OtherNamesBetween = " ; ";

    /// <summary>Takes Concepts out of search. Deleting a Concept does not do this by itself.</summary>
    public Task RemoveFromSearchAsync(IEnumerable<int> conceptIds) =>
        Database.ExecuteSqlAsync(
            $"DELETE FROM ConceptSearch WHERE rowid IN (SELECT value FROM json_each({JsonSerializer.Serialize(conceptIds)}))");

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<RuntimeSettings>().Property(s => s.BridgeChecks).HasConversion<string>();
        model.Entity<Concept>().Property(c => c.HopEvidence).HasConversion(
            e => JsonSerializer.Serialize(e, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<HopEvidence>(json, JsonSerializerOptions.Web));
        model.Entity<Bridge>().Property(b => b.ClosingEvidence).HasConversion(
            e => JsonSerializer.Serialize(e, JsonSerializerOptions.Web),
            json => JsonSerializer.Deserialize<HopEvidence>(json, JsonSerializerOptions.Web));

        model.Entity<KnowledgeJourney>(journey =>
        {
            journey.HasIndex(j => new { j.OwnerId, j.UpdatedAt });
            journey.HasOne<Person>().WithMany().HasForeignKey(j => j.OwnerId).OnDelete(DeleteBehavior.Restrict);
            journey.HasMany(j => j.Concepts).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.CrossLinks).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.Visits).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.Readings).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.LooseTopics).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.Bridges).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.HasMany(j => j.Eras).WithOne().HasForeignKey("JourneyId").IsRequired();
            journey.Ignore(j => j.Tray);
            journey.Property(j => j.Subject).HasConversion<string>();
            journey.Property(j => j.Sharing).HasConversion<string>().HasMaxLength(10);
            // The library's shared journeys, newest first.
            journey.HasIndex(j => new { j.Sharing, j.UpdatedAt });
            // A public link is found by its token alone.
            journey.Property(j => j.PublicToken).HasMaxLength(Tokens.Length);
            journey.HasIndex(j => j.PublicToken).IsUnique().HasFilter("PublicToken IS NOT NULL");
            // So is a journey on the Public list, and the list itself is those that have one.
            journey.Property(j => j.ListedToken).HasMaxLength(Tokens.Length);
            journey.HasIndex(j => j.ListedToken).IsUnique().HasFilter("ListedToken IS NOT NULL");
            // Whoever holds the lock: removing a Person lets their locks go.
            journey.HasOne<Person>().WithMany().HasForeignKey(j => j.LockedById).OnDelete(DeleteBehavior.Restrict);
            journey.Ignore(j => j.Root);
            // How it began, in columns of its own (Began_Way and so on), kept in the database only.
            journey.ComplexProperty(j => j.Began, began =>
            {
                began.Property(b => b.Way).HasConversion<string>().HasMaxLength(10);
                began.Property(b => b.From).HasConversion<string>().HasMaxLength(10);
                began.Property(b => b.Agent).HasMaxLength(AgentTokenLimits.MaxName);
            });
        });
        model.Entity<Concept>(concept =>
        {
            concept.ToTable("Concepts");
            concept.HasOne(c => c.Parent).WithMany().HasForeignKey("ParentId").OnDelete(DeleteBehavior.Cascade);
            // A Section belongs to its Concept's text now, or to an earlier Version of it, and moves between the two.
            concept.HasMany(c => c.Sections).WithOne().HasForeignKey("ConceptId").OnDelete(DeleteBehavior.Cascade);
            concept.HasMany(c => c.EarlierSections).WithOne().HasForeignKey("EarlierConceptId").OnDelete(DeleteBehavior.Cascade);
            concept.HasMany(c => c.Pages).WithOne().HasForeignKey("ConceptId").IsRequired().OnDelete(DeleteBehavior.Cascade);
            concept.HasMany(c => c.Events).WithOne().HasForeignKey("ConceptId").IsRequired().OnDelete(DeleteBehavior.Cascade);
            concept.Property(c => c.Origin).HasConversion<string>();
            concept.Property(c => c.Reader).HasMaxLength(Readers.MaxName);
            concept.HasOne<Person>().WithMany().HasForeignKey(c => c.ReaderId).OnDelete(DeleteBehavior.Restrict);
            concept.Property(c => c.AnchorSourceId).HasMaxLength(40);
            concept.Property(c => c.AnchorKey).HasMaxLength(1_000);
            concept.Ignore(c => c.Anchor);
            concept.Ignore(c => c.Status);
            concept.HasIndex("JourneyId", nameof(Concept.NameKey)).IsUnique()
                .HasFilter("ExploredAt IS NOT NULL").HasDatabaseName("IX_Concepts_ExploredOnce");
            concept.HasIndex("JourneyId").IsUnique()
                .HasFilter("ParentId IS NULL").HasDatabaseName("IX_Concepts_OneRoot");
            // A Bridge's stones go with the Bridge: removing it deletes them first, and this only tidies. Where it starts
            // and ends are set first, so that its From and To are not taken for this.
            model.Entity<Bridge>().HasOne(b => b.From).WithMany().HasForeignKey("FromId").IsRequired();
            model.Entity<Bridge>().HasOne(b => b.To).WithMany().HasForeignKey("ToId");
            concept.HasOne<Bridge>().WithMany().HasForeignKey(c => c.BridgeId).OnDelete(DeleteBehavior.SetNull);
            concept.Property(c => c.HopLabel).HasMaxLength(MapLimits.Label);
            // Checked at the end of a statement, not row by row, so that deleting a journey's Loose topics and Concepts
            // together never trips it. A Loose topic is never deleted while a Concept points at it.
            concept.HasOne<LooseTopic>().WithMany().HasForeignKey(c => c.LooseTopicId).OnDelete(DeleteBehavior.NoAction);
            // A Loose topic joins the map once at most.
            concept.HasIndex(c => c.LooseTopicId).IsUnique().HasFilter("LooseTopicId IS NOT NULL");
        });
        model.Entity<LinkedPage>(page =>
        {
            page.ToTable("LinkedPages");
            page.Property(p => p.Url).HasMaxLength(MapLimits.ItemKey);
            page.Property(p => p.Title).HasMaxLength(200);
            page.Property(p => p.Reader).HasMaxLength(Readers.MaxName);
            page.HasIndex("ConceptId", nameof(LinkedPage.Url)).IsUnique();
            // People are never deleted, only removed, so what they added stays theirs.
            page.HasOne<Person>().WithMany().HasForeignKey(p => p.PersonId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DatedEvent>(dated =>
        {
            dated.ToTable("DatedEvents");
            dated.Property(e => e.Name).HasMaxLength(MapLimits.Name);
            dated.Property(e => e.Date).HasMaxLength(EventDate.MaxLength);
            dated.Property(e => e.Quote).HasMaxLength(DatedEvent.MaxQuote);
            dated.Property(e => e.Visibility).HasConversion<string>().HasMaxLength(10);
            // The agent that gave it, if one did. Its Person isn't a key, as a Section's isn't.
            dated.Property(e => e.AgentName).HasMaxLength(AgentTokenLimits.MaxName);
            dated.Property(e => e.AgentReader).HasMaxLength(Readers.MaxName);
        });
        model.Entity<Era>(era =>
        {
            era.ToTable("Eras");
            era.Property(e => e.Name).HasMaxLength(MapLimits.Name);
            era.Property(e => e.Date).HasMaxLength(EventDate.MaxLength);
            era.Property(e => e.AgentName).HasMaxLength(AgentTokenLimits.MaxName);
            era.Property(e => e.AgentReader).HasMaxLength(Readers.MaxName);
            // It outlives the Concept it is about.
            era.HasOne(e => e.Concept).WithMany().HasForeignKey("ConceptId").OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<LooseTopic>(loose =>
        {
            loose.ToTable("LooseTopics");
            // Its id is made with it, so a new one added to a journey is saved as new.
            loose.Property(l => l.Id).ValueGeneratedNever();
            loose.Property(l => l.Name).HasMaxLength(MapLimits.Name);
            loose.Property(l => l.NameKey).HasMaxLength(MapLimits.Name);
            loose.Property(l => l.Why).HasMaxLength(MapLimits.Why);
            loose.Property(l => l.Reader).HasMaxLength(Readers.MaxName);
            // People are never deleted, only removed, so what they named stays theirs.
            loose.HasOne<Person>().WithMany().HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Restrict);
            loose.HasOne<ChatEntry>().WithMany().HasForeignKey(l => l.FromReplyId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<Bridge>(bridge =>
        {
            bridge.ToTable("Bridges");
            bridge.Property(b => b.Id).ValueGeneratedNever();
            // A Bridge goes with the Concept it starts from, and its stones with it, as they grow from that Concept.
            bridge.HasOne(b => b.From).WithMany().HasForeignKey("FromId").IsRequired().OnDelete(DeleteBehavior.Cascade);
            // A Bridge between two Concepts keeps its stones when the Concept it ends on goes: deleting it takes an
            // uncemented Bridge first, and a cemented one stays as a branch with no end.
            bridge.HasOne(b => b.To).WithMany().HasForeignKey("ToId").OnDelete(DeleteBehavior.SetNull);
            bridge.Property(b => b.Why).HasMaxLength(MapLimits.Why);
            bridge.Property(b => b.Reach).HasConversion<string>().HasMaxLength(10);
            bridge.Property(b => b.Reader).HasMaxLength(Readers.MaxName);
            // People are never deleted, only removed, so what they asked for stays theirs.
            bridge.HasOne<Person>().WithMany().HasForeignKey(b => b.PersonId).OnDelete(DeleteBehavior.Restrict);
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
            section.Property(s => s.Visibility).HasConversion<string>().HasMaxLength(10);
            // The agent that wrote it, if one did. Its Person isn't a key, as a file's agent may be someone elsewhere.
            section.Ignore(s => s.Agent);
            section.Property(s => s.AgentName).HasMaxLength(AgentTokenLimits.MaxName);
            section.Property(s => s.AgentReaderId);
            section.Property(s => s.AgentReader).HasMaxLength(Readers.MaxName);
            section.HasMany(s => s.Highlights).WithOne().HasForeignKey("SectionId").IsRequired();
            section.HasMany(s => s.Passages).WithOne().HasForeignKey("SectionId").IsRequired();
            section.OwnsOne(s => s.Asset, asset =>
            {
                asset.Property(a => a.SourceId).HasMaxLength(40);
                asset.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
                asset.Property(a => a.MediaType).HasMaxLength(100);
            });
            // Sound, film and documents, one row each, in the order their Source gave them.
            section.OwnsMany(s => s.Media, media =>
            {
                media.ToTable("SectionMedia");
                media.WithOwner().HasForeignKey("SectionId");
                media.Property<int>("Id");
                media.HasKey("Id");
                media.Property(a => a.SourceId).HasMaxLength(40);
                media.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
                media.Property(a => a.MediaType).HasMaxLength(100);
            });
        });
        model.Entity<Highlight>(highlight =>
        {
            highlight.ToTable("Highlights");
            highlight.HasOne(h => h.Topic).WithMany().HasForeignKey("TopicId").IsRequired();
            // People are never deleted, only removed, so what they highlighted stays theirs.
            highlight.HasOne<Person>().WithMany().HasForeignKey(h => h.PersonId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Visit>(visit =>
        {
            visit.ToTable("Visits");
            visit.HasOne(v => v.Concept).WithMany().HasForeignKey("ConceptId").IsRequired();
            // People are never deleted, only removed, so their Visits stay theirs.
            visit.HasOne<Person>().WithMany().HasForeignKey(v => v.PersonId).OnDelete(DeleteBehavior.Restrict);
            visit.HasIndex("JourneyId", nameof(Visit.PersonId));
        });
        model.Entity<JourneyReading>(reading =>
        {
            reading.ToTable("JourneyReadings");
            reading.HasKey("JourneyId", nameof(JourneyReading.PersonId));
            reading.HasOne<Person>().WithMany().HasForeignKey(r => r.PersonId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Passage>(passage =>
        {
            passage.ToTable("Passages");
            passage.HasIndex("SectionId", nameof(Passage.Number)).IsUnique();
            passage.Property(p => p.SourceId).HasMaxLength(40);
            passage.Property(p => p.Presentation).HasConversion<string>();
            passage.Property(p => p.Visibility).HasConversion<string>().HasMaxLength(10);
        });
        model.Entity<ModelCall>(call =>
        {
            call.ToTable("ModelCalls");
            call.Property(c => c.Kind).HasConversion<string>();
            // Kept when what it was for is deleted, so that the totals still count what was spent.
            call.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(c => c.JourneyId).OnDelete(DeleteBehavior.SetNull);
            call.HasOne<Concept>().WithMany().HasForeignKey(c => c.ConceptId).OnDelete(DeleteBehavior.SetNull);
            call.HasIndex(c => c.At);
            // People are never deleted, only removed, so what they asked for stays theirs.
            call.HasOne<Person>().WithMany().HasForeignKey(c => c.PersonId).OnDelete(DeleteBehavior.Restrict);
            call.HasIndex(c => new { c.PersonId, c.At });
            // Kept when the token is revoked, so that Costs can still show what agents asked for.
            call.HasOne<AgentToken>().WithMany().HasForeignKey(c => c.AgentTokenId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<Person>(person =>
        {
            person.ToTable("People");
            person.Property(p => p.Name).HasMaxLength(Readers.MaxName);
            // Unique whatever its case, as SQLite compares it, among People who aren't removed: a removed Person's address
            // can be invited again.
            person.Property(p => p.Email).HasMaxLength(Lapillos.People.MaxEmail).UseCollation("NOCASE");
            person.HasIndex(p => p.Email).IsUnique().HasFilter("RemovedAt IS NULL");
            person.Property(p => p.Role).HasConversion<string>().HasMaxLength(10);
            person.HasOne<Person>().WithMany().HasForeignKey(p => p.InvitedById).OnDelete(DeleteBehavior.Restrict);
            // The owner, made with the database. The database sets when, and SignInSetup their name.
            person.HasData(new Person
            {
                Id = Lapillos.People.Owner,
                Name = "",
                Role = PersonRole.Admin,
                CreatedAt = Lapillos.People.OwnerMadeAt,
            });
        });
        model.Entity<Invite>(invite =>
        {
            invite.ToTable("Invites");
            invite.Property(i => i.TokenHash).HasMaxLength(64);
            invite.HasIndex(i => i.TokenHash).IsUnique();
            invite.Property(i => i.Role).HasConversion<string>().HasMaxLength(10);
            invite.Property(i => i.Email).HasMaxLength(Lapillos.People.MaxEmail).UseCollation("NOCASE");
            invite.Property(i => i.Note).HasMaxLength(Lapillos.People.MaxNote);
            invite.HasOne<Person>().WithMany().HasForeignKey(i => i.CreatedById).OnDelete(DeleteBehavior.Restrict);
            invite.HasOne<Person>().WithMany().HasForeignKey(i => i.UsedById).OnDelete(DeleteBehavior.Restrict);
            invite.Ignore(i => i.IsSetup);
        });
        model.Entity<Session>(session =>
        {
            session.ToTable("Sessions");
            session.Property(s => s.TokenHash).HasMaxLength(64);
            session.HasIndex(s => s.TokenHash).IsUnique();
            session.Property(s => s.Device).HasMaxLength(Lapillos.People.MaxDevice);
            session.Property(s => s.HowSignedIn).HasConversion<string>().HasMaxLength(20);
            session.HasOne<Person>().WithMany().HasForeignKey(s => s.PersonId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Passkey>(passkey =>
        {
            passkey.ToTable("Passkeys");
            passkey.Property(p => p.CredentialId).HasMaxLength(1023);
            passkey.HasIndex(p => p.CredentialId).IsUnique();
            passkey.Property(p => p.Name).HasMaxLength(Lapillos.People.MaxDevice);
            passkey.HasOne<Person>().WithMany().HasForeignKey(p => p.PersonId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<SignInLink>(link =>
        {
            link.ToTable("SignInLinks");
            link.Property(l => l.TokenHash).HasMaxLength(64);
            link.HasIndex(l => l.TokenHash).IsUnique();
            link.Property(l => l.Kind).HasConversion<string>().HasMaxLength(10);
            link.HasOne<Person>().WithMany().HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<Person>().WithMany().HasForeignKey(l => l.CreatedById).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<Chat>(chat =>
        {
            chat.ToTable("Chats");
            // A Chat goes with its journey or its Concept.
            chat.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(c => c.JourneyId).OnDelete(DeleteBehavior.Cascade);
            chat.HasOne<Concept>().WithMany().HasForeignKey(c => c.ConceptId).OnDelete(DeleteBehavior.Cascade);
            // People are never deleted, only removed, and a removed Person's Chats are deleted then.
            chat.HasOne<Person>().WithMany().HasForeignKey(c => c.PersonId).OnDelete(DeleteBehavior.Restrict);
            chat.HasIndex(c => new { c.ConceptId, c.PersonId }).IsUnique();
            chat.HasIndex(c => new { c.JourneyId, c.PersonId });
            // SQLite takes no two empty values to be the same, so the one about the whole journey needs an index of its own.
            chat.HasIndex(c => new { c.JourneyId, c.PersonId }, "IX_Chats_WholeJourney").IsUnique().HasFilter("ConceptId IS NULL");
            chat.HasMany(c => c.Messages).WithOne().HasForeignKey("ChatId").OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ChatEntry>(entry =>
        {
            entry.ToTable("ChatEntries");
            entry.Property(m => m.Speaker).HasConversion<string>().HasMaxLength(10);
        });
        model.Entity<JourneyLink>(link =>
        {
            link.ToTable("JourneyLinks");
            // A link goes with either journey, and with the Concept it was started from.
            link.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(l => l.FromJourneyId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<Concept>().WithMany().HasForeignKey(l => l.FromConceptId).OnDelete(DeleteBehavior.Cascade);
            link.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(l => l.ToJourneyId).OnDelete(DeleteBehavior.Cascade);
            // People are never deleted, only removed.
            link.HasOne<Person>().WithMany().HasForeignKey(l => l.PersonId).OnDelete(DeleteBehavior.Restrict);
            link.HasIndex(l => l.ToJourneyId).IsUnique();
            link.HasIndex(l => l.FromJourneyId);
            link.HasIndex(l => l.FromConceptId);
        });
        model.Entity<JourneyPlan>(plan =>
        {
            plan.ToTable("JourneyPlans");
            plan.HasKey(p => p.JourneyId);
            // It goes with its journey.
            plan.HasOne<KnowledgeJourney>().WithOne().HasForeignKey<JourneyPlan>(p => p.JourneyId).OnDelete(DeleteBehavior.Cascade);
            // Read and replaced whole, never searched by what is in it.
            plan.Property(p => p.State).HasConversion(
                s => JsonSerializer.Serialize(s, JsonSerializerOptions.Web),
                s => JsonSerializer.Deserialize<PlanState>(s, JsonSerializerOptions.Web)!);
        });
        AgentTokenModel.Configure(model);
        AskModel.Configure(model);
        model.Entity<JourneyAsset>(asset =>
        {
            asset.ToTable("JourneyAssets");
            // Its id is made with it, as its file is named by it before its row is saved.
            asset.Property(a => a.Id).ValueGeneratedNever();
            // It goes with its journey. Its file goes too, as the server deletes the journey's folder after.
            asset.HasOne<KnowledgeJourney>().WithMany(j => j.Assets).HasForeignKey(a => a.JourneyId).OnDelete(DeleteBehavior.Cascade);
            asset.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
            asset.Property(a => a.Origin).HasConversion<string>().HasMaxLength(20);
            asset.Property(a => a.Title).HasMaxLength(AssetLimits.Title);
            asset.Property(a => a.MediaType).HasMaxLength(100);
            asset.Property(a => a.Sha256).HasMaxLength(64);
            asset.Property(a => a.Visibility).HasConversion<string>().HasMaxLength(10);
            asset.Property(a => a.Reader).HasMaxLength(Readers.MaxName);
            asset.Property(a => a.AgentName).HasMaxLength(AgentTokenLimits.MaxName);
            // People are never deleted, only removed, so what they supplied stays theirs.
            asset.HasOne<Person>().WithMany().HasForeignKey(a => a.PersonId).OnDelete(DeleteBehavior.Restrict);
            asset.HasMany(a => a.Associations).WithOne().HasForeignKey(a => a.AssetId).OnDelete(DeleteBehavior.Cascade);
            asset.Ignore(a => a.Content);
            asset.Ignore(a => a.Referenced);
            asset.Property(a => a.Text).HasMaxLength(AssetLimits.MaxDiagramText);
            asset.Ignore(a => a.Map);
            asset.Property(a => a.MapPlace).HasMaxLength(MapDefinition.MaxPlace);
            asset.Property(a => a.MapGooglePlaceId).HasMaxLength(MapDefinition.MaxGooglePlaceId);
            // An extracted Asset stays when the Section or the Concept it was copied from goes, and says what they were.
            asset.HasOne(a => a.FromSection).WithMany().HasForeignKey(a => a.FromSectionId).OnDelete(DeleteBehavior.SetNull);
            asset.HasOne(a => a.FromConcept).WithMany().HasForeignKey(a => a.FromConceptId).OnDelete(DeleteBehavior.SetNull);
            asset.OwnsOne(a => a.Derivation, from =>
            {
                from.Property(d => d.ConceptName).HasColumnName("FromConceptName").HasMaxLength(MapLimits.StartName);
                from.Property(d => d.At).HasColumnName("FromAt");
                from.Property(d => d.Version).HasColumnName("FromVersion");
                from.Property(d => d.Model).HasColumnName("FromModel");
                from.Property(d => d.Provider).HasColumnName("FromProvider");
                from.Property(d => d.Agent).HasColumnName("FromAgent").HasMaxLength(AgentTokenLimits.MaxName);
                from.Property(d => d.WrittenAt).HasColumnName("FromWrittenAt");
                from.Property(d => d.Personal).HasColumnName("FromPersonal");
            });
        });
        model.Entity<Association>(association =>
        {
            association.ToTable("Associations");
            // An Association goes with the Concept it links, when its branch is deleted, and the Asset stays.
            association.HasOne(a => a.Concept).WithMany().HasForeignKey("ConceptId").IsRequired().OnDelete(DeleteBehavior.Cascade);
            association.HasIndex(nameof(Association.AssetId), "ConceptId").IsUnique();
            association.HasIndex("ConceptId");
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
    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        d => d, d => DateTime.SpecifyKind(d, DateTimeKind.Utc));
}
