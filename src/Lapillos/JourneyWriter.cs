using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>
/// Makes every change to saved Knowledge Journeys. Writing carries on, and is saved, after the reader leaves.
/// Relies on being the only running instance.
/// </summary>
/// <param name="spending">Records what each request cost. Nothing is recorded without it.</param>
public class JourneyWriter(
    IServiceScopeFactory scopes, ConceptGenerator generator, ILanguageModel model, ILogger<JourneyWriter> log,
    Spending? spending = null)
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(3);

    /// <summary>Changes take milliseconds, so one at a time keeps parallel writing from colliding.</summary>
    private readonly SemaphoreSlim _changing = new(1);
    private readonly ConcurrentDictionary<int, RequestKind> _writing = [];

    /// <param name="Found">False when there is no such Concept for this Owner.</param>
    /// <param name="Events">Empty when the Concept is busy, or the request makes no sense for its status.</param>
    public record Answer(bool Found, ChannelReader<JourneyEvent>? Events);

    /// <param name="reader">Who starts it, as <see cref="IReaderIdentity"/> names them.</param>
    public async Task<KnowledgeJourney> StartAsync(
        string startingConcept, string ownerId, bool useWikipedia = false, bool useZotero = false, string? reader = null)
    {
        var journey = KnowledgeJourney.Start(startingConcept, ownerId, DateTime.UtcNow, useWikipedia, useZotero, reader);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        db.Add(journey);
        await db.SaveChangesAsync();
        return journey;
    }

    /// <summary>Saves a journey made from another reader's export, ready to search.</summary>
    /// <param name="lastRead">Where that reader's reading last stopped, if it did.</param>
    public async Task ImportAsync(KnowledgeJourney journey, Concept? lastRead)
    {
        await _changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Ids set the order of Concepts on the map, so each is saved in its turn: saved together, with Sections that lead
            // to later ones, they could be given ids in another order.
            var concepts = journey.Concepts.ToList();
            var sections = concepts.ToDictionary(c => c, c => c.Sections.ToList());
            var links = journey.CrossLinks.ToList();
            var visits = journey.Visits.ToList();
            journey.Concepts.Clear();
            journey.CrossLinks.Clear();
            journey.Visits.Clear();
            foreach (var concept in concepts) concept.Sections.Clear();
            db.Add(journey);
            await db.SaveChangesAsync();
            foreach (var concept in concepts)
            {
                journey.Concepts.Add(concept);
                await db.SaveChangesAsync();
            }
            // A Section can lead to any Concept, so they all come after the Concepts.
            foreach (var concept in concepts)
            {
                concept.Sections.AddRange(sections[concept]);
                await db.SaveChangesAsync();
            }
            // Neither leads to another of its kind, so each kind is saved in the order it was added.
            journey.CrossLinks.AddRange(links);
            journey.Visits.AddRange(visits);
            await db.SaveChangesAsync();
            if (lastRead is not null)
            {
                journey.PickUpAt(lastRead);
                await db.SaveChangesAsync();
            }
            foreach (var concept in concepts) await db.IndexAsync(concept);
            await transaction.CommitAsync();
        }
        finally
        {
            _changing.Release();
        }
    }

    public async Task<KnowledgeJourney?> FindAsync(Guid journeyId, string ownerId)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await LoadAsync(scope.ServiceProvider.GetRequiredService<LapillosDb>(), journeyId, ownerId, null);
    }

    /// <summary>
    /// Deletes a Knowledge Journey with everything in it, for good. Writing still under way for it finds nothing
    /// to save, and ends.
    /// </summary>
    /// <returns>False when there is no such journey for this Owner.</returns>
    public async Task<bool> DeleteAsync(Guid journeyId, string ownerId)
    {
        await _changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = db.Journeys.Where(j => j.Id == journeyId && j.OwnerId == ownerId);
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.RemoveFromSearchAsync(await journey.SelectMany(j => j.Concepts).Select(c => c.Id).ToListAsync());
            // Its Concepts, Sections and Cross-links go with it, by the database's cascading deletes.
            var deleted = await journey.ExecuteDeleteAsync() > 0;
            await transaction.CommitAsync();
            return deleted;
        }
        finally
        {
            _changing.Release();
        }
    }

    public Task<bool> OpenAsync(Guid journeyId, string ownerId, int conceptId) =>
        ChangeAsync(journeyId, ownerId, conceptId, (journey, concept) => journey.Open(concept, DateTime.UtcNow));

    /// <summary>Whether the Section at this position has already been made into a topic of its own.</summary>
    public async Task<bool> HasTopicAsync(Guid journeyId, string ownerId, int conceptId, int section)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Where(j => j.Id == journeyId && j.OwnerId == ownerId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections)
            .AnyAsync(s => s.Position == section && s.Topic != null);
    }

    /// <summary>
    /// True when these words were highlighted in this Concept before, so they already lead to a topic and the model
    /// won't be asked to name one.
    /// </summary>
    public async Task<bool> HasHighlightTopicAsync(Guid journeyId, string ownerId, int conceptId, string words)
    {
        await using var scope = scopes.CreateAsyncScope();
        var highlighted = await scope.ServiceProvider.GetRequiredService<LapillosDb>().Journeys
            .Where(j => j.Id == journeyId && j.OwnerId == ownerId)
            .SelectMany(j => j.Concepts).Where(c => c.Id == conceptId)
            .SelectMany(c => c.Sections).SelectMany(s => s.Highlights)
            .Select(h => h.Words)
            .ToListAsync();
        // Compared as KnowledgeJourney.FindHighlighted compares them.
        return highlighted.Any(h => Concept.KeyOf(h) == Concept.KeyOf(words));
    }

    /// <param name="question">What the reader asks, for <see cref="RequestKind.Question"/>.</param>
    /// <param name="section">
    /// The position of the Section to name, for <see cref="RequestKind.OwnTopic"/>, or that holds the highlight.
    /// </param>
    /// <param name="highlight">What the reader highlighted, for <see cref="RequestKind.Highlight"/>.</param>
    /// <param name="start">Where in the Section it starts, as <see cref="Highlight.Start"/> counts.</param>
    /// <param name="reader">Who asks, named on a topic they make.</param>
    public async Task<Answer> AskAsync(
        Guid journeyId, string ownerId, int conceptId, RequestKind kind,
        string? question = null, int? section = null, string? highlight = null, int start = 0, string? reader = null)
    {
        ConceptRequest? request = null;
        Concept? existing = null;
        Concept? topic = null;
        CrossLink? link = null;
        var found = await ChangeAsync(journeyId, ownerId, conceptId, (journey, concept) =>
        {
            var expected = kind == RequestKind.Explore ? ExplorationStatus.Unexplored : ExplorationStatus.Reading;
            if (concept.Status != expected || _writing.ContainsKey(concept.Id)) return;

            var part = section is null ? null : concept.Sections.Find(s => s.Position == section);
            if (kind is RequestKind.OwnTopic or RequestKind.Highlight)
            {
                if (part is null) return;
                // Named before, so it is never named again.
                topic = highlight is null ? part.Topic : journey.FindHighlighted(concept, highlight);
                if (topic is not null)
                {
                    if (highlight is not null)
                        journey.MakeTopic(concept, part, highlight, start, new(topic.Name, ""), DateTime.UtcNow);
                    return;
                }
            }

            if (kind == RequestKind.Explore)
            {
                var linksBefore = journey.CrossLinks.Count;
                var shown = journey.Resolve(concept, DateTime.UtcNow);
                if (shown != concept)
                {
                    existing = shown;
                    link = journey.CrossLinks.Skip(linksBefore).SingleOrDefault();
                    return;
                }
            }
            _writing[concept.Id] = kind;
            request = journey.RequestFor(concept, kind, question, part, highlight);
        });

        var events = Channel.CreateUnbounded<JourneyEvent>();
        if (existing is not null)
        {
            events.Writer.TryWrite(new AlreadyOnMapEvent(View.Id(existing), link is null ? null : View.Of(link)));
            events.Writer.TryWrite(new FinishedEvent());
            events.Writer.Complete();
        }
        else if (topic is not null)
        {
            events.Writer.TryWrite(new ConnectedEvent("", [View.Of(topic)], []));
            events.Writer.TryWrite(new FinishedEvent());
            events.Writer.Complete();
        }
        else if (request is not null)
        {
            _ = Task.Run(() => WriteAsync(journeyId, ownerId, conceptId, request, section, start, reader, events.Writer));
        }
        else
        {
            return new(found, null);
        }
        return new(true, events.Reader);
    }

    private async Task WriteAsync(
        Guid journeyId, string ownerId, int conceptId, ConceptRequest request, int? section, int start, string? reader,
        ChannelWriter<JourneyEvent> events)
    {
        JourneyEvent last = new FinishedEvent();
        // Told from inside the model's calls, so recorded between events, and once more at the end.
        var used = new ConcurrentQueue<ModelUsage>();
        try
        {
            using var limit = new CancellationTokenSource(TimeLimit);
            var text = new StringBuilder();
            var about = new SummaryEvent("", null);
            IReadOnlyList<SuggestedCrossLink> links = [];
            await foreach (var e in generator.StreamAsync(request, limit.Token, used.Enqueue))
            {
                await RecordAsync(journeyId, conceptId, request.Kind, used);
                switch (e)
                {
                    case TextEvent chunk:
                        text.Append(chunk.Chunk);
                        events.TryWrite(new WritingEvent(chunk.Chunk));
                        break;
                    case AssetEvent found:
                        events.TryWrite(new PicturedEvent(View.Of(found.Asset)));
                        break;
                    case TextCompleteEvent complete:
                        var writtenAt = DateTime.UtcNow;
                        await ChangeAsync(journeyId, ownerId, conceptId, (journey, concept) => journey.AddSection(
                            concept, text.ToString(), complete.Model ?? model.Name, writtenAt, complete.Wikipedia, complete.Cited, complete.Asset, complete.Zotero));
                        events.TryWrite(new WrittenEvent(
                            writtenAt, complete.Wikipedia, [.. complete.Cited.Select(View.Of)],
                            complete.Asset is null ? null : View.Of(complete.Asset), complete.Zotero));
                        break;
                    case SummaryEvent s: about = s; break;
                    case CrossLinksEvent l: links = l.Links; break;
                    case RelatedTopicsEvent named when section is { } position:
                        events.TryWrite(await MakeTopicAsync(
                            journeyId, ownerId, conceptId, position, request.Highlight, start, named.Topics.Single(), reader));
                        break;
                    case RelatedTopicsEvent topics:
                        events.TryWrite(await ConnectAsync(journeyId, ownerId, conceptId, about, links, topics.Topics));
                        break;
                }
            }
        }
        catch (Exception e)
        {
            log.LogError(e, "Generation failed ({Kind})", request.Kind);
            last = e switch
            {
                LanguageModelException { Problem: ModelProblem.OutOfQuota } quota =>
                    new FailedEvent(quota.Message, FailedEvent.OutOfQuota, quota.Provider),
                LanguageModelException => new FailedEvent(e.Message),
                OperationCanceledException => new FailedEvent("This took too long to write."),
                _ => new FailedEvent("Something went wrong while writing this."),
            };
        }
        await RecordAsync(journeyId, conceptId, request.Kind, used);
        // Free the Concept first, so that the reader can ask again as soon as they hear.
        _writing.TryRemove(conceptId, out _);
        events.TryWrite(last);
        events.Complete();
    }

    private async Task RecordAsync(Guid journeyId, int conceptId, RequestKind kind, ConcurrentQueue<ModelUsage> used)
    {
        List<ModelUsage> calls = [];
        while (used.TryDequeue(out var call)) calls.Add(call);
        if (spending is null || calls.Count == 0) return;
        try
        {
            await spending.RecordAsync(calls, journeyId, conceptId, kind);
        }
        catch (Exception e)
        {
            // What it cost is worth knowing, but not worth losing what was written.
            log.LogError(e, "What writing cost couldn't be recorded ({Kind})", kind);
        }
    }

    private async Task<JourneyEvent> ConnectAsync(
        Guid journeyId, string ownerId, int conceptId, SummaryEvent about,
        IReadOnlyList<SuggestedCrossLink> links, IReadOnlyList<RelatedTopic> topics)
    {
        List<Concept> newConcepts = [];
        List<CrossLink> newLinks = [];
        await ChangeAsync(journeyId, ownerId, conceptId, (journey, concept) =>
        {
            var (concepts, crossLinks) = (journey.Concepts.Count, journey.CrossLinks.Count);
            journey.Connect(concept, about.Text, links, topics, DateTime.UtcNow, about.Subject);
            newConcepts = [.. journey.Concepts.Skip(concepts)];
            newLinks = [.. journey.CrossLinks.Skip(crossLinks)];
        });
        // Their ids exist only now that they are saved.
        return new ConnectedEvent(about.Text, [.. newConcepts.Select(View.Of)], [.. newLinks.Select(View.Of)]);
    }

    private async Task<JourneyEvent> MakeTopicAsync(
        Guid journeyId, string ownerId, int conceptId, int position, string? highlight, int start, RelatedTopic named,
        string? reader)
    {
        List<Concept> topics = [];
        List<CrossLink> newLinks = [];
        await ChangeAsync(journeyId, ownerId, conceptId, (journey, concept) =>
        {
            var crossLinks = journey.CrossLinks.Count;
            var section = concept.Sections.Single(s => s.Position == position);
            topics = [highlight is null
                ? journey.MakeTopic(concept, section, named, DateTime.UtcNow, reader)
                : journey.MakeTopic(concept, section, highlight, start, named, DateTime.UtcNow, reader)];
            newLinks = [.. journey.CrossLinks.Skip(crossLinks)];
        });
        return new ConnectedEvent("", [.. topics.Select(View.Of)], [.. newLinks.Select(View.Of)]);
    }

    private async Task<bool> ChangeAsync(
        Guid journeyId, string ownerId, int conceptId, Action<KnowledgeJourney, Concept> change)
    {
        await _changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await LoadAsync(db, journeyId, ownerId, conceptId);
            if (journey?.Concepts.Find(c => c.Id == conceptId) is not { } concept) return false;
            await using var transaction = await db.Database.BeginTransactionAsync();
            change(journey, concept);
            await db.SaveChangesAsync();
            await db.IndexAsync(concept);
            await transaction.CommitAsync();
            return true;
        }
        finally
        {
            _changing.Release();
        }
    }

    private async Task<KnowledgeJourney?> LoadAsync(LapillosDb db, Guid journeyId, string ownerId, int? withTextOf)
    {
        var journey = await db.FindJourneyAsync(journeyId, ownerId, withTextOf);
        foreach (var concept in journey?.Concepts ?? []) concept.IsWriting = _writing.ContainsKey(concept.Id);
        return journey;
    }
}
