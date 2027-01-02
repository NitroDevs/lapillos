using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What became of a change an agent asked for through the MCP server.</summary>
public enum AgentChange
{
    Done,
    CannotReviseStart,
    /// <summary>No such Concept or Section in the journey, or none of the agent's own to change.</summary>
    NotFound,
    /// <summary>The Concept is being written, so it can't be changed yet.</summary>
    Busy,
    /// <summary>The map already has a Concept by that name, or the two Concepts are already joined.</summary>
    AlreadyThere,
    /// <summary>The Concept has as many Sections as one may.</summary>
    Full,
    /// <summary>It cites a PDF that the journey doesn't keep.</summary>
    DocumentNotFound,
    /// <summary>It would replace Eras another Person's agent gave, and only the journey's owner may.</summary>
    ErasOfOthers,
    /// <summary>Someone else has written the Concept, which the agent was to be the first to do.</summary>
    WrittenByOthers,
    AskClosed,
    /// <summary>The Concept's text isn't the one that was asked about or read.</summary>
    TextChanged,
    /// <summary>A stone before it on the Bridge the agent is writing has no text yet.</summary>
    NotYet,
}

/// <param name="Concept">The Concept that was added or changed, saved, when it was.</param>
/// <param name="Section">The Section that was added or written again, saved, when it was.</param>
/// <param name="Link">The Cross-link that was added, saved, when it was.</param>
/// <param name="Existing">
/// The Concept already on the map by that name, for <see cref="AgentChange.AlreadyThere"/>, or the one to write first, for
/// <see cref="AgentChange.NotYet"/>.
/// </param>
public record AgentResult(
    AgentChange Change, Concept? Concept = null, Section? Section = null, CrossLink? Link = null, Concept? Existing = null);

/// <summary>
/// The changes an agent makes to a journey's parts through the MCP server (ADR 0017), as the Person its token is theirs.
/// The caller checks first that they may edit the journey. None asks the app's model for anything.
/// </summary>
public partial class JourneyWriter
{
    /// <summary>The most Sections one Concept's text has, as an imported Concept may.</summary>
    public const int MostSections = 500;

    // Record the first answer in the same transaction as the write. A retry after a lost response
    // must not append the same answer twice. More topics can add several Concepts, and so can a topic made of
    // a part of the text, once it is named, and a whole Bridge.
    private static async Task<bool> RecordAnswerAsync(LapillosDb db, Ask? taken)
    {
        if (taken is null or { Kind: Ask.Explore })
        {
            return true;
        }

        var ask = await db.Asks.FindAsync(taken.Id);
        if (ask is not { State: AskState.Taken } || ask.TokenId != taken.TokenId ||
            (ask.Kind is not (Ask.Topics or Ask.WriteBridge) && !ask.MakesTopic && ask.WrittenAt is not null))
        {
            return false;
        }

        ask.WrittenAt ??= DateTime.UtcNow;
        return true;
    }

    /// <summary>Keeps which Bridge an ask was answered with.</summary>
    private static async Task KeepBridgeOfAsync(LapillosDb db, Ask? taken, Bridge bridge)
    {
        if (taken is not null && await db.Asks.FindAsync(taken.Id) is { } ask)
        {
            ask.BridgeId = bridge.Id;
        }
    }

    /// <summary>Adds a Concept under one on the map, unless the map already has one by that name.</summary>
    public async Task<AgentResult> AddConceptByAgentAsync(
        Guid journeyId, Guid personId, int parentId, string name, string why, string? reader, ConceptAnchor? anchor, Ask? ask = null)
    {
        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(journeyId, personId, parentId, async (db, journey, parent) =>
        {
            if ((journey.FindOnMap(name) ?? journey.Named(name)) is { } existing)
            {
                result = new(AgentChange.AlreadyThere, Existing: existing);
                return;
            }

            result = await RecordAnswerAsync(db, ask)
                ? new(AgentChange.Done, journey.AddByAgent(parent, name, why, DateTime.UtcNow, reader, personId, anchor))
                : new(AgentChange.AskClosed);
        });
        return result;
    }

    /// <summary>
    /// Makes the Section or Highlight an ask is about a topic, by the name the agent gives it, as the app's model would: a
    /// Concept the map has by that name already is led to instead. The topic is the Person's own, as they thought of it.
    /// </summary>
    public async Task<AgentResult> MakeTopicByAgentAsync(Guid personId, string name, string why, string? reader, ConceptAnchor? anchor, Ask ask)
    {
        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(ask.JourneyId, personId, ask.ConceptIds[0], async (db, journey, concept) =>
        {
            if (concept.Sections.Find(s => s.Id == ask.SectionId) is not { } section)
            {
                result = new(AgentChange.TextChanged);
                return;
            }

            // The name of one merged into this Concept means this Concept too, and a part can't lead to where it is.
            if (Concept.KeyOf(name) == concept.NameKey || journey.FindOnMap(name) == concept)
            {
                result = new(AgentChange.AlreadyThere, Existing: concept);
                return;
            }

            if (await db.Asks.FindAsync(ask.Id) is not { TopicId: null } kept || !await RecordAnswerAsync(db, ask))
            {
                result = new(AgentChange.AskClosed);
                return;
            }

            var now = DateTime.UtcNow;
            var named = new RelatedTopic(KnowledgeJourney.Tidy(name), why) { Anchor = anchor };
            var topic = ask.Words is { } words
                ? journey.MakeTopic(concept, section, words, ask.Start ?? 0, named, now, reader, personId)
                : journey.MakeTopic(concept, section, named, now, reader, personId);
            // A new one has its id only once it is saved.
            await db.SaveChangesAsync();
            kept.TopicId = topic.Id;
            result = new(AgentChange.Done, topic);
        });
        return result;
    }

    /// <summary>Adds a Section to the end of a Concept's text: its first makes the Concept an explored one.</summary>
    /// <param name="section">Checked by <see cref="JourneyImport.AgentSection"/>, and not yet saved.</param>
    /// <param name="ask">One that explores the Concept must be first to write. A follow-up appends to existing text.</param>
    public async Task<AgentResult> AddSectionByAgentAsync(
        Guid journeyId, Guid personId, int conceptId, Section section, AgentWriter agent, string? summary = null, Ask? ask = null)
    {
        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(journeyId, personId, conceptId, async (db, journey, concept) =>
        {
            if (_writing.ContainsKey(concept.Id))
            {
                result = new(AgentChange.Busy);
                return;
            }

            // Words can be named as a topic that had its text by then, which the ask has nothing to add to.
            if (ask is { MakesTopic: true } && ask.Explores(conceptId) && concept.ExploredAt < ask.WrittenAt)
            {
                result = new(AgentChange.WrittenByOthers);
                return;
            }

            // Once a part of its own is there, it was the first, whatever a reader had written after it.
            if (ask?.Explores(conceptId) == true && concept.Sections.Count > 0
                && !concept.Sections.Concat(concept.EarlierSections).Any(s => s.Agent?.Name == agent.Name && s.Agent.ReaderId == personId))
            {
                result = new(AgentChange.WrittenByOthers);
                return;
            }

            if (!await KeepsDocumentsAsync(db, journeyId, section, []))
            {
                result = new(AgentChange.DocumentNotFound);
                return;
            }

            if (concept.Sections.Count >= MostSections)
            {
                result = new(AgentChange.Full);
                return;
            }

            // The first Section makes the Concept explored, and the map can't hold two explored Concepts of one name.
            if (concept.Status == ExplorationStatus.Unexplored && journey.FindOnMap(concept.Name) is { } existing
                && existing != concept)
            {
                result = new(AgentChange.AlreadyThere, Existing: existing);
                return;
            }

            // Each stone follows on from the text of the one before.
            if (ask is { Kind: Ask.WriteBridge } && concept.ExploredAt is null
                && AskEndpoints.ToWrite(journey, ask) is [var first, ..] && first != concept)
            {
                result = new(AgentChange.NotYet, Existing: first);
                return;
            }

            if (!await RecordAnswerAsync(db, ask))
            {
                result = new(AgentChange.AskClosed);
                return;
            }

            journey.AddSection(
                concept, section.Text, section.Model, DateTime.UtcNow, section.Sources, section.Passages, null, section.Provider,
                null, agent);
            if (summary is not null && concept.Sections.Count == 1 && concept.Summary.Length == 0)
            {
                concept.Revise(null, null, summary);
            }

            if (ask is { Kind: Ask.WriteBridge } && AskEndpoints.ToWrite(journey, ask) is { } left
                && await db.Asks.FindAsync(ask.Id) is { } kept)
            {
                (kept.Done, kept.Of) = (ask.ConceptIds.Count - left.Count, ask.ConceptIds.Count);
            }

            result = new(AgentChange.Done, concept, concept.Sections[^1]);
        });
        if (result is { Change: AgentChange.Done, Section: { } added })
        {
            await KeepWrittenDiagramsAsync(journeyId, personId, [added.Id], agent.Name);
        }

        return result;
    }

    /// <summary>
    /// Whether the journey keeps every PDF a Section cites, other than those cited already: a citation leads to the
    /// journey's own copy, so one of another journey's would lead nowhere.
    /// </summary>
    private static async Task<bool> KeepsDocumentsAsync(LapillosDb db, Guid journeyId, Section section, IEnumerable<Passage> already)
    {
        var cited = section.Passages.Select(SuppliedDocuments.AssetOf).OfType<Guid>().Distinct()
            .Except(already.Select(SuppliedDocuments.AssetOf).OfType<Guid>()).ToList();
        return cited.Count == 0 || await db.Assets.CountAsync(
            a => a.JourneyId == journeyId && a.Kind == AssetKind.Document && cited.Contains(a.Id)) == cited.Count;
    }

    /// <summary>Joins two Concepts with a Cross-link, unless a Connection or another Cross-link already does.</summary>
    public async Task<AgentResult> AddCrossLinkByAgentAsync(Guid journeyId, Guid personId, int fromId, int toId, string label)
    {
        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(journeyId, personId, fromId, (journey, from) =>
        {
            if (journey.Concepts.Find(c => c.Id == toId) is not { } to)
            {
                return;
            }

            result = journey.LinkByAgent(from, label, to, DateTime.UtcNow) is { } link
                ? new(AgentChange.Done, Link: link)
                : new(AgentChange.AlreadyThere);
        });
        return result;
    }

    /// <summary>
    /// Writes one of the agent's own Sections of a Concept's text now again, as a new Version of that text, which keeps
    /// the text it had as an earlier one. Only a Section it wrote for this Person can be.
    /// </summary>
    /// <param name="section">Checked by <see cref="JourneyImport.AgentSection"/>, and not yet saved.</param>
    public async Task<AgentResult> ReviseSectionByAgentAsync(
        Guid journeyId, Guid personId, int sectionId, Section section, AgentWriter agent)
    {
        if (await ConceptOfSectionAsync(journeyId, sectionId) is not { } conceptId)
        {
            return new(AgentChange.NotFound);
        }

        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(journeyId, personId, conceptId, async (db, journey, concept) =>
        {
            if (concept.Sections.Find(s => s.Id == sectionId) is not { } old || old.AgentReaderId != personId)
            {
                return;
            }

            if (_writing.ContainsKey(concept.Id))
            {
                result = new(AgentChange.Busy);
                return;
            }

            await LoadPassagesAsync(db, concept.Sections);
            // One it cites already may have been deleted since.
            if (!await KeepsDocumentsAsync(db, journeyId, section, old.Passages))
            {
                result = new(AgentChange.DocumentNotFound);
                return;
            }

            // Its earlier text was from a PDF, whether or not the agent still cites one.
            if (old.DrawsOnDocuments && !section.DrawsOnDocuments)
            {
                section.Sources.Add(new(SuppliedDocuments.Id, SourceUse.NothingSuitable));
            }

            var now = DateTime.UtcNow;
            var rewritten = concept.Sections.OrderBy(s => s.Position)
                .Select(s => s == old
                    ? new RewrittenSection(
                        section.Text, section.Model, section.Provider, now, section.Sources, section.Passages, null, [], agent)
                    : RewrittenSection.Kept(s))
                .ToList();
            int position = old.Position;
            if (journey.Refresh(concept, rewritten, now) > 0)
            {
                result = new(AgentChange.Done, concept, concept.Sections.Single(s => s.Position == position));
            }
        });
        // Only the Section written again is new writing: the others are the text it had, carried into the new Version.
        if (result is { Change: AgentChange.Done, Section: { } revised })
        {
            await KeepWrittenDiagramsAsync(journeyId, personId, [revised.Id], agent.Name);
        }

        return result;
    }

    /// <summary>
    /// Makes the agent's Sections a Concept's whole text, one for each it has, whoever wrote those: the Person asked for it
    /// (ADR 0046). The text it had is kept as an earlier Version. Each keeps its heading, as when the app's model writes it
    /// afresh, and its picture and media while it still cites what they are of.
    /// </summary>
    /// <param name="version">The Version of the text the agent read, so that nothing is replaced unread.</param>
    /// <param name="sections">Checked by <see cref="JourneyImport.AgentSection"/>, and not yet saved.</param>
    public async Task<AgentResult> RewriteConceptByAgentAsync(
        Guid personId, int version, IReadOnlyList<Section> sections, string? summary, AgentWriter agent, Ask ask)
    {
        AgentResult result = new(AgentChange.NotFound);
        List<int> written = [];
        await ChangeAsync(ask.JourneyId, personId, ask.ConceptIds[0], async (db, journey, concept) =>
        {
            if (_writing.ContainsKey(concept.Id))
            {
                result = new(AgentChange.Busy);
                return;
            }

            var earlier = concept.Sections.OrderBy(s => s.Position).ToList();
            if (earlier.Count != sections.Count || earlier.FirstOrDefault()?.Version != version)
            {
                result = new(AgentChange.TextChanged);
                return;
            }

            await LoadPassagesAsync(db, earlier);
            var already = earlier.SelectMany(s => s.Passages).ToList();
            foreach (var section in sections)
            {
                // One it cites already may have been deleted since.
                if (!await KeepsDocumentsAsync(db, ask.JourneyId, section, already))
                {
                    result = new(AgentChange.DocumentNotFound);
                    return;
                }
            }

            if (!await RecordAnswerAsync(db, ask))
            {
                result = new(AgentChange.AskClosed);
                return;
            }

            var now = DateTime.UtcNow;
            List<string> names = [.. concept.MergedNames, .. concept.OtherNames];
            journey.Refresh(concept, [.. earlier.Zip(sections, (old, section) => Rewritten(old, section, names, now, agent))], now);
            if (summary is not null)
            {
                concept.Revise(null, null, summary);
            }

            // They have their ids only once they are saved, and PDFs are named only in what isn't saved yet.
            await NameDocumentsAsync(db);
            await db.SaveChangesAsync();
            written = [.. concept.Sections.Select(s => s.Id)];
            result = new(AgentChange.Done, concept);
        });
        if (written.Count > 0)
        {
            await KeepWrittenDiagramsAsync(ask.JourneyId, personId, written, agent.Name);
        }

        return result;
    }

    private static RewrittenSection Rewritten(Section old, Section section, List<string> names, DateTime now, AgentWriter agent)
    {
        // Its earlier text was from a PDF, whether or not the agent still cites one.
        if (old.DrawsOnDocuments && !section.DrawsOnDocuments)
        {
            section.Sources.Add(new(SuppliedDocuments.Id, SourceUse.NothingSuitable));
        }

        bool Cites(Asset asset) => section.Passages.Exists(p => p.SourceId == asset.SourceId && p.Title == asset.Title);
        return new(
            ConceptGenerator.WithHeadingOf(old.Text, section.Text, names), section.Model, section.Provider, now, section.Sources, section.Passages,
            old.Asset is { } picture && Cites(picture) ? picture.Copy() : null, [.. old.Media.Where(Cites).Select(m => m.Copy())], agent);
    }

    /// <summary>Changes the name, the reason or the summary of a Concept the agent added for this Person.</summary>
    public async Task<AgentResult> ReviseConceptByAgentAsync(
        Guid journeyId, Guid personId, int conceptId, string? name, string? why, string? summary)
    {
        AgentResult result = new(AgentChange.NotFound);
        await ChangeAsync(journeyId, personId, conceptId, (journey, concept) =>
        {
            if (concept.Parent is null)
            {
                result = new(AgentChange.CannotReviseStart);
                return;
            }

            if (concept.Origin != ConceptOrigin.Agent || concept.ReaderId != personId)
            {
                return;
            }

            result = Revise(journey, concept, name, why, summary);
        });
        return result;
    }

    public async Task<AgentResult> RenameJourneyAsync(Guid journeyId, Guid ownerId, string name)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        int rootId = await db.Journeys.Allowing(ownerId, JourneyAccess.Owner)
            .Where(j => j.Id == journeyId).SelectMany(j => j.Concepts)
            .Where(c => c.Parent == null).Select(c => c.Id).SingleOrDefaultAsync();
        AgentResult result = new(AgentChange.NotFound);
        if (rootId != 0)
        {
            await ChangeAsync(journeyId, ownerId, rootId, (journey, root) =>
                result = Revise(journey, root, KnowledgeJourney.Tidy(name), null, null), need: JourneyAccess.Owner);
        }

        return result;
    }

    private static AgentResult Revise(KnowledgeJourney journey, Concept concept, string? name, string? why, string? summary)
    {
        if (name is not null
            && new[] { journey.FindOnMap(name), journey.Named(name) }.FirstOrDefault(c => c is not null && c != concept) is { } existing)
        {
            return new(AgentChange.AlreadyThere, Existing: existing);
        }

        if (name is not null && name != concept.Name)
        {
            foreach (var stone in journey.ChildrenOf(concept).Where(c => c.BridgeId is not null))
            {
                stone.WikipediaLinked = null;
                stone.HopEvidence = null;
            }

            foreach (var bridge in journey.Bridges.Where(b => b.To == concept))
            {
                bridge.ClosingWikipediaLinked = null;
                bridge.ClosingEvidence = null;
            }
        }

        concept.Revise(name, why, summary);
        journey.Changed(DateTime.UtcNow);
        return new(AgentChange.Done, concept);
    }

    private async Task<int?> ConceptOfSectionAsync(Guid journeyId, int sectionId)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        return await db.Journeys.Where(j => j.Id == journeyId).SelectMany(j => j.Concepts)
            .Where(c => c.Sections.Any(s => s.Id == sectionId))
            .Select(c => (int?)c.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>Loads the Passages of Sections already loaded, for a change that carries them over.</summary>
    private static Task LoadPassagesAsync(LapillosDb db, IEnumerable<Section> sections)
    {
        var ids = sections.Select(s => s.Id).ToList();
        return db.Set<Section>().Where(s => ids.Contains(s.Id)).Include(s => s.Passages).LoadAsync();
    }

    /// <summary>As the other <c>ChangeAsync</c>, for a change that reads more from the database first.</summary>
    private async Task<bool> ChangeAsync(
        Guid journeyId, Guid personId, int conceptId, Func<LapillosDb, KnowledgeJourney, Concept, Task> change)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, personId, conceptId, JourneyAccess.Edit);
            if (journey?.Concepts.Find(c => c.Id == conceptId) is not { } concept)
            {
                return false;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            await change(db, journey, concept);
            await NameDocumentsAsync(db);
            await db.SaveChangesAsync();
            await db.IndexAsync(concept);
            await transaction.CommitAsync();
            return true;
        }
        finally
        {
            changing.Release();
        }
    }
}
