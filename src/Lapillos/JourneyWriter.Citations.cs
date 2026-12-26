using System.Collections.Concurrent;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

public partial class JourneyWriter
{
    /// <summary>The longest one check may take. Without an answer by then, the citations stay as they are.</summary>
    private static readonly TimeSpan CheckTimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>The longest a check waits for others before it is given up.</summary>
    private static readonly TimeSpan CheckWait = TimeSpan.FromMinutes(10);

    /// <summary>Checks come after the writing and hold no place among those at once, so only a few run together.</summary>
    private readonly SemaphoreSlim checking = new(3);

    /// <summary>
    /// Has the citations of Sections just saved checked, when the server is set to (ADR 0030). Nothing waits for it: the
    /// text is there to read meanwhile, and the Concept is free for more. Whatever stops a check, the text stays as it was
    /// written.
    /// </summary>
    /// <param name="kind">What the Sections were written for, which the check's cost is counted with.</param>
    /// <param name="writer">The model that wrote them, which has seen their Passages already.</param>
    private void CheckCitationsLater(
        Guid journeyId, Guid personId, int conceptId, RequestKind kind, ILanguageModel writer, IReadOnlyList<int> sectionIds)
    {
        if (citationCheck is not { On: true } || sectionIds.Count == 0)
        {
            return;
        }

        try
        {
            work.Run(async () =>
            {
                foreach (int id in sectionIds)
                {
                    try
                    {
                        await CheckCitationsAsync(journeyId, personId, conceptId, kind, writer, id);
                    }
                    catch (Exception e)
                    {
                        // The other Sections are still checked.
                        log.LogWarning(e, "The citations of Section {Section} couldn't be checked, so they stay", id);
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
            // The server is about to start again.
        }
    }

    private async Task CheckCitationsAsync(
        Guid journeyId, Guid personId, int conceptId, RequestKind kind, ILanguageModel writer, int sectionId)
    {
        using (var wait = work.Within(CheckWait))
        {
            await checking.WaitAsync(wait.Token);
        }

        string text;
        CitationCheck.Result? result;
        var used = new ConcurrentQueue<ModelUsage>();
        try
        {
            if (dailyCap is not null && await dailyCap.ReachedAsync(personId) is not null)
            {
                log.LogInformation("The day's cap is reached, so the citations of Section {Section} aren't checked", sectionId);
                return;
            }

            await using var scope = scopes.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<LapillosDb>().Set<Section>().AsNoTracking().Include(s => s.Passages)
                    .SingleOrDefaultAsync(s => s.Id == sectionId) is not { } section)
            {
                return;
            }

            text = section.Text;
            using var limit = work.Within(CheckTimeLimit);
            result = await CitationCheck.CheckAsync(writer.ForRequest(used.Enqueue), text, section.Passages, limit.Token);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "The citations of Section {Section} couldn't be checked, so they stay", sectionId);
            return;
        }
        finally
        {
            try
            {
                // Paid for even when the answer was no use, and counted before the next check asks whether the cap is reached.
                // Nothing is merged meanwhile, which would leave the cost at a Concept that has gone.
                await changing.WaitAsync();
                try
                {
                    await RecordAsync(personId, journeyId, MergedInto(conceptId) ?? conceptId, kind, used);
                }
                finally
                {
                    changing.Release();
                }
            }
            finally
            {
                checking.Release();
            }
        }

        if (result is null)
        {
            return;
        }

        // Counts only: what was cited, and what was quoted from it, may be the reader's own.
        log.LogInformation(
            "Checked {Citations} citations of Section {Section} ({Kind}): {Unsupported} had no support, {Misquoted} were misquoted, {Unjudged} weren't judged",
            result.Citations, sectionId, kind, result.Unsupported, result.Misquoted, result.Unjudged);
        if (result.Removed > 0)
        {
            await RemoveCitationsAsync(journeyId, personId, conceptId, sectionId, text, result.Text);
        }
    }

    /// <summary>
    /// Saves a Section's text without the citations that failed, unless the text has changed since it was read. It may have
    /// become an earlier Version's meanwhile, and every copy of it carried into a new one is the same text. Merging may have
    /// moved it to another Concept, under a heading that names the one it was about.
    /// </summary>
    private async Task RemoveCitationsAsync(Guid journeyId, Guid personId, int conceptId, int sectionId, string was, string text)
    {
        // Diagrams are known by where their fence starts, which moves up as citations before it go.
        var before = MermaidFences.Find(was).ToList();
        var after = MermaidFences.Find(text).ToList();
        if (!before.Select(f => f.Text).SequenceEqual(after.Select(f => f.Text)))
        {
            log.LogWarning("Taking citations out of Section {Section} would change a Diagram in it, so they stay", sectionId);
            return;
        }

        // A Concept that has gone changes nothing, so the one it was merged into is tried, if there is one.
        int? at = conceptId;
        while (at is { } id && !await ChangeAsync(journeyId, personId, id, RemoveAsync))
        {
            at = MergedInto(id);
        }

        async Task RemoveAsync(LapillosDb db, KnowledgeJourney journey, Concept concept)
        {
            var all = concept.Sections.Concat(concept.EarlierSections).ToList();
            var copies = SectionCopies.Of([.. all.Select(s => (s.Id, s.CarriedFromId))]);
            var sections = all.Where(s => copies.Of(s.Id) == copies.Of(sectionId) && HeadingsBefore(was, s.Text) is not null)
                .ToDictionary(s => s, s => HeadingsBefore(was, s.Text)!);
            await LoadPassagesAsync(db, sections.Keys);
            foreach (var (section, heading) in sections)
            {
                journey.RemoveCitations(section, heading + text, DateTime.UtcNow);
            }

            var headingOf = sections.ToDictionary(s => s.Key.Id, s => s.Value.Length);
            var ids = headingOf.Keys.ToList();
            foreach (var asset in before.Count == 0 ? []
                : await db.Assets.Where(a => a.JourneyId == journeyId && a.FromSectionId != null && ids.Contains(a.FromSectionId.Value)).ToListAsync())
            {
                int start = headingOf[asset.FromSectionId!.Value];
                if (asset.Derivation is { } found && before.FindIndex(f => start + f.At == found.At) is >= 0 and var i)
                {
                    asset.Derivation = found with { At = start + after[i].At };
                }
            }
        }
    }

    /// <summary>
    /// What a text has before another that is otherwise the same: nothing, or a heading from each merge that moved it. Null
    /// when anything else about it differs.
    /// </summary>
    private static string? HeadingsBefore(string was, string text)
    {
        if (!text.EndsWith(was, StringComparison.Ordinal))
        {
            return null;
        }

        string before = text[..^was.Length];
        for (string rest = before; rest.Length > 0;)
        {
            string heading = $"{ConceptGenerator.HeadingOf(rest)}\n\n";
            if (heading.Length == 2 || !rest.StartsWith(heading, StringComparison.Ordinal))
            {
                return null;
            }

            rest = rest[heading.Length..];
        }

        return before;
    }
}
