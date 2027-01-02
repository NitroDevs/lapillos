using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>What became of a change a Person made to an Event by hand.</summary>
public enum EventChange
{
    /// <summary>Saved, or it already was so.</summary>
    Done,
    /// <summary>No such Event in a journey they may edit.</summary>
    NotFound,
    /// <summary>It was given for someone else, and they don't own the journey.</summary>
    NotTheirs,
    /// <summary>Its Concept has another of that name and date.</summary>
    Twice,
    /// <summary>It was corrected since they looked at it.</summary>
    Stale,
}

public partial class JourneyWriter
{
    /// <summary>
    /// Corrects an Event by a Person's own hand (ADR 0037). It is theirs from then on, and agents leave it as it is. Words
    /// given for it that it didn't have must be in what its Concept cites now.
    /// </summary>
    /// <exception cref="ImportException">What is given can't be taken.</exception>
    public Task<EventChange> CorrectEventAsync(Guid journeyId, int eventId, Guid personId, EventCorrector by, EventRequest to)
    {
        string? quote = TimelineChecks.OneLine(to.Quote) is { Length: > 0 } words ? words : null;
        var made = JourneyImport.EventFrom(TimelineChecks.OneLine(to.Name), to.Date?.Trim(), quote, null, null, DateTime.UtcNow);
        return ChangeEventAsync(journeyId, eventId, personId, (journey, concept, old) =>
        {
            if (to.WrittenAt is { } seen && seen.ToUniversalTime().Ticks != old.WrittenAt.Ticks)
            {
                return EventChange.Stale;
            }

            // A file may have brought one with spaces that are tidied here.
            string? was = TimelineChecks.OneLine(old.Quote);
            if ((old.Name, old.Date, was) == (made.Name, made.Date, made.Quote))
            {
                return EventChange.Done;
            }

            if (concept.Events.Exists(e => e != old && e.IsSame(made)))
            {
                return EventChange.Twice;
            }

            if (quote is not null && quote != was && new Timelines.CitedText(concept.Sections).Find(quote) is null)
            {
                throw new ImportException($"These words aren't in any Passage that \"{concept.Name}\" cites now. Copy them from one, or leave them out.", "$.quote");
            }

            old.Correct(made, by);
            return EventChange.Done;
        });
    }

    /// <summary>Removes an Event, by a Person's own hand. An agent that dates its Concept again may give it again.</summary>
    public Task<EventChange> RemoveEventAsync(Guid journeyId, int eventId, Guid personId) =>
        ChangeEventAsync(journeyId, eventId, personId, (_, concept, old) => concept.Events.Remove(old) ? EventChange.Done : EventChange.NotFound);

    /// <param name="change">Changes the Event, or its Concept's list of them, or says why not.</param>
    private async Task<EventChange> ChangeEventAsync(
        Guid journeyId, int eventId, Guid personId, Func<KnowledgeJourney, Concept, DatedEvent, EventChange> change)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.Allowing(personId, JourneyAccess.Edit)
                .Include(j => j.Concepts.Where(c => c.Events.Any(e => e.Id == eventId))).ThenInclude(c => c.Events)
                .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Passages)
                .AsSplitQuery()
                .SingleOrDefaultAsync(j => j.Id == journeyId);
            if (journey?.Concepts is not [var concept])
            {
                return EventChange.NotFound;
            }

            var dated = concept.Events.Single(e => e.Id == eventId);
            if (journey.OwnerId != personId && dated.AgentReaderId != personId)
            {
                return EventChange.NotTheirs;
            }

            var result = change(journey, concept, dated);
            if (result == EventChange.Done && db.ChangeTracker.HasChanges())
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

    /// <summary>
    /// Gives Concepts their Events, and the journey its Eras, for an agent (ADR 0037). Each list given replaces the whole of
    /// what there was: of a Concept's Events, those agents gave for this Person. Everything is saved,
    /// or nothing. The caller checks first that the Person may edit the journey.
    /// </summary>
    /// <param name="concepts">The Concepts to date. None, when null.</param>
    /// <param name="eras">Every Era of the journey. They stay as they are, when null.</param>
    /// <param name="ask">
    /// The ask to find dates it is for, if it is for one. Events are only added then, and what was read is recorded as it is for
    /// the app's own model, so that nobody reads it for dates again (ADR 0049).
    /// </param>
    /// <exception cref="ImportException">Something given can't be taken. Every problem is in it, with where it is.</exception>
    public async Task<AgentChange> SetTimelineByAgentAsync(
        Guid journeyId, Guid personId, AgentWriter agent, string model,
        IReadOnlyList<AgentConceptEvents>? concepts, IReadOnlyList<AgentEraPart>? eras, Ask? ask = null)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.Allowing(personId, JourneyAccess.Edit)
                .Include(j => j.Concepts).ThenInclude(c => c.Events)
                .Include(j => j.Eras).ThenInclude(e => e.Concept)
                .AsSplitQuery()
                .SingleOrDefaultAsync(j => j.Id == journeyId);
            if (journey is null)
            {
                return AgentChange.NotFound;
            }

            var ids = (concepts ?? []).Select(c => JourneyEndpoints.IdOf(c?.ConceptId ?? "")).ToList();
            var texts = await db.Set<Concept>().AsNoTracking()
                .Where(c => ids.Contains(c.Id) && EF.Property<Guid>(c, "JourneyId") == journeyId)
                .Include(c => c.Sections).ThenInclude(s => s.Passages)
                .AsSplitQuery()
                .ToDictionaryAsync(c => c.Id, c => c.Sections);
            var giving = new TimelineGiving(journey, personId, agent, model, DateTime.UtcNow);
            var reading = ask is null ? null : await DatesRead.OfAsync(db, ask, eras is null ? ids : [.. journey.Concepts.Select(c => c.Id)]);
            for (int i = 0; i < ids.Count; i++)
            {
                giving.Date($"$.concepts[{i}]", journey.Concepts.Find(c => c.Id == ids[i]), concepts![i], new(texts.GetValueOrDefault(ids[i]) ?? []), reading);
            }

            if (eras is not null)
            {
                giving.Divide(eras);
            }

            if (giving.Finish() is { } refused)
            {
                return refused;
            }

            if (reading is not null)
            {
                // Cancelled at this moment, or gone to another agent.
                if (await db.Asks.FindAsync(ask!.Id) is not { State: AskState.Taken } kept || kept.TokenId != ask.TokenId)
                {
                    return AgentChange.AskClosed;
                }

                if (reading.Record(db, journey, lookedAtEras: eras is not null, DateTime.UtcNow))
                {
                    kept.WrittenAt ??= DateTime.UtcNow;
                }
            }

            await db.SaveChangesAsync();
            return AgentChange.Done;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>What an agent's call for an ask to find dates says it read, and the record that it goes in.</summary>
    private sealed class DatesRead
    {
        private readonly Ask ask;
        private readonly JourneyPlan? plan;
        private readonly DatingRecord record;
        private readonly TextsNow texts;
        private readonly Func<Concept, IReadOnlyList<int>> unread;
        private readonly HashSet<int> read = [], concepts = [];
        private bool isAnyRead;

        private DatesRead(Ask ask, JourneyPlan? plan, TextsNow texts)
        {
            (this.ask, this.plan, this.texts) = (ask, plan, texts);
            record = plan?.State.Dating ?? DatingRecord.Unwanted;
            unread = texts.Unread(record.Read);
        }

        public static async Task<DatesRead> OfAsync(LapillosDb db, Ask ask, IReadOnlyCollection<int> conceptIds) =>
            new(ask, await db.Plans.SingleOrDefaultAsync(p => p.JourneyId == ask.JourneyId), await TextsNow.OfAsync(db, conceptIds));

        /// <summary>Takes note of the Sections of a Concept that were read, before it is given any Event.</summary>
        /// <param name="adds">Whether it is then given an Event by a name it doesn't have.</param>
        /// <returns>Why that can't be taken, or nothing.</returns>
        public string? Add(Concept concept, IReadOnlyList<int>? sections, bool adds)
        {
            if (sections is null)
            {
                return $"Say which Sections of \"{concept.Name}\" you read for dates, by their ids.";
            }

            if (sections.Where(s => !texts.Had(concept.Id, s)).Cast<int?>().FirstOrDefault() is { } other)
            {
                return $"\"{concept.Name}\" has no Section {other}. Read it again with read_concept.";
            }

            // Its text would count as read once it has an Event, with nobody having read it.
            var left = unread(concept);
            if (sections.Count == 0 && adds && left.Count > 0)
            {
                return $"\"{concept.Name}\" has text nobody has read for dates yet. Read that first: Section {string.Join(", ", left)}.";
            }

            // Both read it at the same time. What they found may be the same under two names, which only the agent can tell.
            if (adds && sections.Except(left).ToList() is { Count: > 0 } before
                && concept.Events.Exists(e => e.AgentReaderId != ask.PersonId && e.WrittenAt > ask.AskedAt))
            {
                return $"Someone else dated \"{concept.Name}\" meanwhile. See its Events with get_timeline, leave Section {string.Join(", ", before)} out of readSectionIds, and give only Events that are missing.";
            }

            isAnyRead |= sections.Count > 0;
            // With those that counted as read by its Events, which a record now says.
            read.UnionWith(sections);
            read.UnionWith(texts.Of(concept.Id).Except(left));
            concepts.Add(concept.Id);
            return null;
        }

        /// <returns>
        /// Whether that answers the ask: the agent read something, or looked at the Eras with nothing left to read.
        /// </returns>
        public bool Record(LapillosDb db, KnowledgeJourney journey, bool lookedAtEras, DateTime now)
        {
            var after = record with
            {
                Read = [.. record.Read.Union(read)],
                Failures = [.. record.Failures.Where(f => !concepts.Contains(f.Id))],
            };
            if (lookedAtEras)
            {
                // Also where the agent left them as they were, which is an answer.
                after = after with { ErasAt = journey.Concepts.SelectMany(c => c.Events).Select(e => e.WrittenAt).Append(now).Max(), ErasProblem = null };
            }

            var kept = plan;
            if (kept is null)
            {
                kept = new(ask.JourneyId, PlanState.OnlyForDates(now)) { FinishedAt = now };
                db.Add(kept);
            }

            kept.State = kept.State with { Dating = after };
            return isAnyRead || (lookedAtEras && JourneyDating.Left(journey, journey.Concepts, after.Pressed(kept.IsDone), texts).Count == 0);
        }
    }

    /// <summary>One call's changes to a journey's Timeline, made on the journey as it is loaded, to be saved only if all can be.</summary>
    private sealed class TimelineGiving(
        KnowledgeJourney journey, Guid personId, AgentWriter agent, string model, DateTime now)
    {
        private readonly List<ProblemAt> problems = [];
        private readonly HashSet<Concept> dated = [];
        private AgentChange? refused;
        private bool changed;

        private bool IsOwner => journey.OwnerId == personId;

        /// <summary>
        /// Whether an agent gave it for this Person. One from a file says no more for whom, and maybe no agent, and one by the
        /// app's own model has none, so both are the owner's: nobody could correct them otherwise.
        /// </summary>
        private bool IsTheirs(Guid? readerId) => readerId == personId || (readerId is null && IsOwner);

        /// <param name="reading">For an ask to find dates, which only adds.</param>
        public void Date(string path, Concept? concept, AgentConceptEvents? part, Timelines.CitedText text, DatesRead? reading)
        {
            var given = part?.Events;
            if (concept is null)
            {
                problems.Add(new($"{path}.conceptId", "There is no such Concept in this journey."));
                return;
            }

            if (!dated.Add(concept))
            {
                problems.Add(new($"{path}.conceptId", $"\"{concept.Name}\" is given twice. Give all its Events at once."));
                return;
            }

            if (reading is not null)
            {
                // A word misspelt mustn't have its text count as read with no dates.
                if (given is null)
                {
                    problems.Add(new($"{path}.events", $"Give the Events to add to \"{concept.Name}\", or an empty list when it has no dates."));
                    return;
                }

                var names = concept.Events.Select(e => Concept.KeyOf(e.Name)).ToHashSet();
                // By its name alone, as it may be given again with a date or a quote that can't be taken.
                var others = given.Select((e, i) => (Event: (AgentEventPart?)e, Index: i)).Where(e => e.Event?.Name is not { } name || !names.Contains(Concept.KeyOf(name))).ToList();
                if (reading.Add(concept, part!.ReadSectionIds, others.Count > 0) is { } problem)
                {
                    problems.Add(new($"{path}.readSectionIds", problem));
                    return;
                }

                Add(path, concept, others, text);
                return;
            }

            // A word misspelt mustn't take them all away.
            if (given is null)
            {
                problems.Add(new($"{path}.events", $"Give the Events of \"{concept.Name}\", or an empty list to take them away."));
                return;
            }

            // Taken as a whole list, what is to be added would take away the rest.
            if (part!.ReadSectionIds is not null)
            {
                problems.Add(new($"{path}.readSectionIds", "This goes only with the askId of an ask to find dates. Without one, leave it out and give all the Concept's Events."));
                return;
            }

            // What a Person corrected by hand stays as they made it.
            var before = concept.Events.Where(e => e.CorrectedBy is null && IsTheirs(e.AgentReaderId)).ToList();
            // Merging Concepts, or a file, can leave more than are given at once, which must be able to be corrected.
            int most = Math.Max(DatedEvent.MostGiven, before.Count);
            if (given.Count > most)
            {
                problems.Add(new($"{path}.events", $"\"{concept.Name}\" is given more than {most} Events. Keep those that matter most."));
                return;
            }

            var after = concept.Events.Except(before).ToList();
            var taken = after.ToList();
            var byHand = concept.Events.Where(e => e.CorrectedBy is not null).ToList();
            for (int i = 0; i < given.Count; i++)
            {
                if (Read($"{path}.events[{i}]", given[i], concept, text) is not { } made)
                {
                    continue;
                }

                if (byHand.Exists(made.IsSame))
                {
                    continue;
                }

                // Given as it was before, it would be there twice, once wrong. Another of that name the agent gave already is its own.
                if (!before.Exists(made.IsSame) && byHand.Find(e => Concept.KeyOf(e.Name) == Concept.KeyOf(made.Name)) is { } corrected)
                {
                    problems.Add(new($"{path}.events[{i}]",
                        $"A Person corrected \"{corrected.Name}\" by hand, to {corrected.Date}. It stays so: leave it out, or give something else another name."));
                    continue;
                }

                if (taken.Exists(made.IsSame))
                {
                    problems.Add(new($"{path}.events[{i}]", $"\"{concept.Name}\" has the Event \"{made.Name}\" at {made.Date} already, twice in this list or from someone else."));
                    continue;
                }

                var old = before.Find(made.IsSame);
                // One given again as it was stays the one it was.
                var kept = old is not null && old.Name == made.Name && old.Quote == made.Quote ? old : made;
                after.Add(kept);
                taken.Add(kept);
            }

            if (after.Count != concept.Events.Count || after.Except(concept.Events).Any())
            {
                concept.Events.RemoveAll(e => !after.Contains(e));
                concept.Events.AddRange(after.Except(concept.Events).ToList());
                changed = true;
            }
        }

        /// <summary>Adds Events to those a Concept has, whoever gave them.</summary>
        /// <param name="given">Those it doesn't have by their names, each with its place in the list.</param>
        private void Add(string path, Concept concept, List<(AgentEventPart? Event, int Index)> given, Timelines.CitedText text)
        {
            List<DatedEvent> made = [];
            foreach (var (part, i) in given)
            {
                if (Read($"{path}.events[{i}]", part, concept, text) is { } one && !made.Exists(one.IsSame))
                {
                    made.Add(one);
                }
            }

            int room = Math.Max(0, DatedEvent.MostGiven - concept.Events.Count);
            if (made.Count > room)
            {
                problems.Add(new($"{path}.events", $"\"{concept.Name}\" has {concept.Events.Count} Events, and room for {room} more. Keep those that matter most."));
                return;
            }

            concept.Events.AddRange(made);
            changed |= made.Count > 0;
        }

        private DatedEvent? Read(string path, AgentEventPart? part, Concept concept, Timelines.CitedText text)
        {
            if (part is null)
            {
                problems.Add(new(path, $"An Event of \"{concept.Name}\" is empty. Give its name and date."));
                return null;
            }

            if (FormerMarks.Refusal(part.Others) is { } refusal)
            {
                problems.Add(new($"{path}.{FormerMarks.Member}", refusal));
                return null;
            }

            try
            {
                var (made, hasQuote) = TimelineChecks.EventFrom(part.Name, part.Date, part.Quote, agent, model, now, text);
                if (!hasQuote)
                {
                    problems.Add(new($"{path}.quote",
                        $"This isn't in any Passage that the text of \"{concept.Name}\" cites now. Copy it from one, or leave it out."));
                }

                return made;
            }
            catch (ImportException e)
            {
                problems.Add(new(path + e.Path.TrimStart('$'), e.Message));
                return null;
            }
        }

        public void Divide(IReadOnlyList<AgentEraPart> given)
        {
            if (given.Count > Era.Most)
            {
                problems.Add(new("$.eras", $"A journey has at most {Era.Most} Eras."));
                return;
            }

            var read = new List<(int Index, Era Era)>();
            for (int i = 0; i < given.Count; i++)
            {
                var part = given[i];
                var concept = part?.ConceptId is { } id ? journey.Concepts.Find(c => c.Id == JourneyEndpoints.IdOf(id)) : null;
                if (part?.ConceptId is not null && concept is null)
                {
                    problems.Add(new($"$.eras[{i}].conceptId", "There is no such Concept in this journey."));
                }

                try
                {
                    read.Add((i, TimelineChecks.EraFrom(part?.Name, part?.Date, concept, agent, model, now)));
                }
                catch (ImportException e)
                {
                    problems.Add(new($"$.eras[{i}]{e.Path.TrimStart('$')}", e.Message));
                }
            }

            problems.AddRange(JourneyImport.OverlapsOf(read));
            var made = Timelines.InOrder(read.Select(e => e.Era)).ToList();
            if (made.Select(What).SequenceEqual(Timelines.InOrder(journey.Eras).Select(What)))
            {
                return;
            }

            if (!IsOwner && !journey.Eras.TrueForAll(e => IsTheirs(e.AgentReaderId)))
            {
                refused ??= AgentChange.ErasOfOthers;
            }

            journey.Eras.Clear();
            journey.Eras.AddRange(made);
            changed = true;

            static (string, string, int?) What(Era era) => (era.Name, era.Date, era.Concept?.Id);
        }

        /// <returns>Why nothing may be saved, or null when everything may.</returns>
        /// <exception cref="ImportException">Something given can't be taken.</exception>
        public AgentChange? Finish()
        {
            if (journey.Concepts.Sum(c => c.Events.Count) > DatedEvent.MostInJourney)
            {
                problems.Add(new("$.concepts", $"The journey would have more than {DatedEvent.MostInJourney} Events. Keep those that matter most."));
            }

            if (problems.Count > 0)
            {
                throw new ImportException(problems[0].Message, problems[0].Path) { Problems = problems };
            }

            if (refused is null && changed)
            {
                journey.Changed(now);
            }

            return refused;
        }
    }
}
