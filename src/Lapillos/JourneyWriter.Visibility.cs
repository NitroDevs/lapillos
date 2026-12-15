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
}

public partial class JourneyWriter
{
    /// <summary>
    /// Marks a Section of a Concept's text now personal, so that a public link leaves it out, or public again. The caller
    /// checks who may: the owner, or an agent on its own Section.
    /// </summary>
    /// <param name="agentOf">When an agent asks: the Person it writes for. It may change only a Section it wrote for them.</param>
    public Task<VisibilityChange> SetSectionVisibilityAsync(
        Guid journeyId, int sectionId, Visibility visibility, Guid? agentOf = null) =>
        ChangeSectionAsync(journeyId, sectionId, agentOf, section =>
        {
            section.Visibility = visibility;
            return VisibilityChange.Done;
        });

    /// <summary>
    /// Marks one Passage of a Section personal, so that a public link keeps its title and reference but not its text, or
    /// public again. A Passage from a personal Source can't be made public: its Source keeps it back whatever it says.
    /// </summary>
    public Task<VisibilityChange> SetPassageVisibilityAsync(
        Guid journeyId, int sectionId, int number, Visibility visibility, Guid? agentOf = null) =>
        ChangeSectionAsync(journeyId, sectionId, agentOf, section =>
        {
            if (section.Passages.FirstOrDefault(p => p.Number == number) is not { } passage)
            {
                return VisibilityChange.NotFound;
            }

            if (visibility == Visibility.Public && SourceCatalog.IsPersonal(passage.SourceId, passage.ItemKey))
            {
                return VisibilityChange.PersonalSource;
            }

            passage.Visibility = visibility;
            return VisibilityChange.Done;
        });

    private async Task<VisibilityChange> ChangeSectionAsync(
        Guid journeyId, int sectionId, Guid? agentOf, Func<Section, VisibilityChange> change)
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
            if (journey is null || section is null || (agentOf is { } person && section.AgentReaderId != person))
            {
                return VisibilityChange.NotFound;
            }

            var result = change(section);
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
