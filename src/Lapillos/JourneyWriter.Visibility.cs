using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What became of a change to a Section's or Passage's visibility.</summary>
public enum VisibilityChange
{
    /// <summary>Saved, or it already was so.</summary>
    Done,
    /// <summary>No such Section in the journey's text now, or no such Passage in it.</summary>
    NotFound,
    /// <summary>The Passage comes from a personal Source, so it can't be made public.</summary>
    PersonalSource,
    /// <summary>An agent asked to make public what is personal, with a token that doesn't include personal text.</summary>
    PersonalText,
    /// <summary>An agent asked to make public what is personal, in a journey its Person doesn't own.</summary>
    OwnerOnly,
}

/// <summary>Whom an agent asks for, and whether its token includes personal text.</summary>
public readonly record struct AgentRights(Guid PersonId, bool IncludesPersonal)
{
    /// <summary>
    /// Why the agent may not make public what is personal now, or nothing. What a public link leaves out is the owner's to
    /// say, and a token that doesn't include personal text can't make public what it may not read.
    /// </summary>
    internal VisibilityChange? MayNotPublish(KnowledgeJourney journey) =>
        !IncludesPersonal ? VisibilityChange.PersonalText
        : journey.OwnerId != PersonId ? VisibilityChange.OwnerOnly
        : null;
}

public partial class JourneyWriter
{
    /// <summary>
    /// Marks a Section of a Concept's text now personal, so that a public link leaves it out, or public again. The caller
    /// checks who may: the owner, or an agent on its own Section. Copies of the Section carried unchanged between the
    /// Concept's Versions change with it, as they hold the same text.
    /// </summary>
    /// <param name="agent">When an agent asks: for whom. It may change only a Section it wrote for them.</param>
    public Task<VisibilityChange> SetSectionVisibilityAsync(
        Guid journeyId, int sectionId, Visibility visibility, AgentRights? agent = null) =>
        ChangeSectionAsync(journeyId, sectionId, agent, (journey, section) =>
        {
            if (visibility == Visibility.Public && section.Visibility == Visibility.Personal
                && agent?.MayNotPublish(journey) is { } refused)
            {
                return refused;
            }

            section.Visibility = visibility;
            return VisibilityChange.Done;
        });

    /// <summary>
    /// Marks one Passage of a Section personal, so that a public link keeps its title and reference but not its text, or
    /// public again. A Passage from a personal Source can't be made public: its Source keeps it back whatever it says.
    /// </summary>
    public Task<VisibilityChange> SetPassageVisibilityAsync(
        Guid journeyId, int sectionId, int number, Visibility visibility, AgentRights? agent = null) =>
        ChangeSectionAsync(journeyId, sectionId, agent, (journey, section) =>
        {
            if (section.Passages.FirstOrDefault(p => p.Number == number) is not { } passage)
            {
                return VisibilityChange.NotFound;
            }

            if (visibility == Visibility.Public && SourceCatalog.IsPersonal(passage.SourceId, passage.ItemKey))
            {
                return VisibilityChange.PersonalSource;
            }

            if (visibility == Visibility.Public && (passage.Visibility == Visibility.Personal || section.Visibility == Visibility.Personal)
                && agent?.MayNotPublish(journey) is { } refused)
            {
                return refused;
            }

            passage.Visibility = visibility;
            return VisibilityChange.Done;
        });

    private async Task<VisibilityChange> ChangeSectionAsync(
        Guid journeyId, int sectionId, AgentRights? agent, Func<KnowledgeJourney, Section, VisibilityChange> change)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.SingleOrDefaultAsync(j => j.Id == journeyId);
            var section = await db.Journeys.Where(j => j.Id == journeyId)
                .SelectMany(j => j.Concepts).SelectMany(c => c.Sections)
                .Where(s => s.Id == sectionId)
                .Include(s => s.Passages)
                .SingleOrDefaultAsync();
            if (journey is null || section is null || (agent is { } by && section.AgentReaderId != by.PersonId))
            {
                return VisibilityChange.NotFound;
            }

            var result = change(journey, section);
            if (result == VisibilityChange.Done && await ConceptOfSectionAsync(journeyId, sectionId) is { } conceptId)
            {
                var copies = (await SectionCopies.OfConceptAsync(db, conceptId)).With(sectionId);
                foreach (var copy in await db.Set<Section>().Where(s => copies.Contains(s.Id) && s.Id != sectionId)
                    .Include(s => s.Passages).ToListAsync())
                {
                    // One marked apart before copies were marked together may be refused where this one wasn't. Nothing is
                    // saved then.
                    if (change(journey, copy) is not VisibilityChange.Done and var refused)
                    {
                        return refused;
                    }
                }
            }

            if (result == VisibilityChange.Done && db.ChangeTracker.HasChanges())
            {
                journey.Changed(DateTime.UtcNow);
                await db.SaveChangesAsync();
            }

            return result;
        }
        finally
        {
            changing.Release();
        }
    }
}
