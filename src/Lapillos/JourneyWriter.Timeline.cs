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
    /// <summary>A public link would show what it left out, and they don't own the journey.</summary>
    OwnerOnly,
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
        if (to.Visibility is not { } visibility || !Enum.IsDefined(visibility))
        {
            throw new ImportException("Say visibility: public or personal.", "$.visibility");
        }

        string? quote = OneLine(to.Quote) is { Length: > 0 } words ? words : null;
        var made = JourneyImport.EventFrom(OneLine(to.Name), to.Date?.Trim(), quote, visibility, null, null, DateTime.UtcNow);
        return ChangeEventAsync(journeyId, eventId, personId, (journey, concept, old) =>
        {
            if (to.WrittenAt is { } seen && seen.ToUniversalTime().Ticks != old.WrittenAt.Ticks)
            {
                return EventChange.Stale;
            }

            // A file may have brought one with spaces that are tidied here.
            string? was = OneLine(old.Quote);
            if ((old.Name, old.Date, was, old.Visibility) == (made.Name, made.Date, made.Quote, made.Visibility))
            {
                return EventChange.Done;
            }

            if (concept.Events.Exists(e => e != old && e.IsSame(made)))
            {
                return EventChange.Twice;
            }

            var text = new Timelines.CitedText(concept.Sections);
            if (quote is not null && quote != was && text.Find(quote, Timelines.Reader.OfAll) is null)
            {
                throw new ImportException($"These words aren't in any Passage that \"{concept.Name}\" cites now. Copy them from one, or leave them out.", "$.quote");
            }

            // Taking away a quote of personal text would show the Event too.
            bool IsPublic(DatedEvent e) => Timelines.Shown([e], text, Timelines.Reader.OfPublic).Count > 0;
            if (journey.OwnerId != personId && IsPublic(made) && !IsPublic(old))
            {
                return EventChange.OwnerOnly;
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

    private static string? OneLine(string? text) => text is null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    /// <summary>
    /// Gives Concepts their Events, and the journey its Eras, for an agent (ADR 0037). Each list given replaces the whole of
    /// what there was: of a Concept's Events, those agents gave for this Person that its token may see. Everything is saved,
    /// or nothing. The caller checks first that the Person may edit the journey.
    /// </summary>
    /// <param name="mayRead">Of the Passages kept back as personal, which the agent may read, where its token includes personal text.</param>
    /// <param name="concepts">The Concepts to date. None, when null.</param>
    /// <param name="eras">Every Era of the journey. They stay as they are, when null.</param>
    /// <exception cref="ImportException">Something given can't be taken. Every problem is in it, with where it is.</exception>
    public async Task<AgentChange> SetTimelineByAgentAsync(
        Guid journeyId, AgentRights rights, Func<Passage, bool> mayRead, AgentWriter agent, string model,
        IReadOnlyList<AgentConceptEvents>? concepts, IReadOnlyList<AgentEraPart>? eras)
    {
        await changing.WaitAsync();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var journey = await db.Journeys.Allowing(rights.PersonId, JourneyAccess.Edit)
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
            var giving = new TimelineGiving(journey, rights, mayRead, agent, model, DateTime.UtcNow);
            for (int i = 0; i < ids.Count; i++)
            {
                giving.Date($"$.concepts[{i}]", journey.Concepts.Find(c => c.Id == ids[i]), concepts![i]?.Events, new(texts.GetValueOrDefault(ids[i]) ?? []));
            }

            if (eras is not null)
            {
                giving.Divide(eras);
            }

            if (giving.Finish() is { } refused)
            {
                return refused;
            }

            await db.SaveChangesAsync();
            return AgentChange.Done;
        }
        finally
        {
            changing.Release();
        }
    }

    /// <summary>One call's changes to a journey's Timeline, made on the journey as it is loaded, to be saved only if all can be.</summary>
    private sealed class TimelineGiving(
        KnowledgeJourney journey, AgentRights rights, Func<Passage, bool> mayRead, AgentWriter agent, string model, DateTime now)
    {
        private readonly List<ProblemAt> problems = [];
        private readonly HashSet<Concept> dated = [];
        private AgentChange? refused;
        private bool changed;

        private readonly Timelines.Reader reader = Timelines.Reader.Agent(rights.IncludesPersonal, mayRead, rights.PersonId, journey);

        private bool IsOwner => journey.OwnerId == rights.PersonId;

        /// <summary>
        /// Whether an agent gave it for this Person. One from a file says no more for whom, and maybe no agent, so it is the
        /// owner's, who imported it: nobody could correct it otherwise.
        /// </summary>
        private bool IsTheirs(Guid? readerId) => readerId == rights.PersonId || (readerId is null && IsOwner);

        public void Date(string path, Concept? concept, IReadOnlyList<AgentEventPart>? given, Timelines.CitedText text)
        {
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

            // A word misspelt mustn't take them all away.
            if (given is null)
            {
                problems.Add(new($"{path}.events", $"Give the Events of \"{concept.Name}\", or an empty list to take them away."));
                return;
            }

            // What the token can't see isn't the agent's to take away unknowing.
            var seen = Timelines.Shown(concept.Events, text, reader).Select(e => e.Event).ToList();
            // What a Person corrected by hand stays as they made it.
            var before = seen.Where(e => e.CorrectedBy is null && IsTheirs(e.AgentReaderId)).ToList();
            // Merging Concepts, or a file, can leave more than are given at once, which must be able to be corrected.
            int most = Math.Max(DatedEvent.MostGiven, before.Count);
            if (given.Count > most)
            {
                problems.Add(new($"{path}.events", $"\"{concept.Name}\" is given more than {most} Events. Keep those that matter most."));
                return;
            }

            var after = concept.Events.Except(before).ToList();
            var taken = seen.Except(before).ToList();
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
                    // One the token can't see is not told of. It may be hidden because the Person made it personal.
                    if (seen.Contains(corrected))
                    {
                        problems.Add(new($"{path}.events[{i}]",
                            $"A Person corrected \"{corrected.Name}\" by hand, to {corrected.Date}. It stays so: leave it out, or give something else another name."));
                    }

                    continue;
                }

                // Only among those it can see: a refusal would tell of one that is hidden.
                if (taken.Exists(made.IsSame))
                {
                    problems.Add(new($"{path}.events[{i}]", $"\"{concept.Name}\" has the Event \"{made.Name}\" at {made.Date} already, twice in this list or from someone else."));
                    continue;
                }

                var old = before.Find(made.IsSame);
                if (made.Visibility == Visibility.Public
                    && (old?.Visibility == Visibility.Personal || (made.Quote is { } quote && text.Find(quote, Timelines.Reader.OfPublic) is null)))
                {
                    Refuse(rights.MayNotPublish(journey));
                }

                // One given again as it was stays the one it was.
                var kept = old is not null && old.Name == made.Name && old.Quote == made.Quote && old.Visibility == made.Visibility ? old : made;
                after.RemoveAll(e => made.IsSame(e) && IsLeftBehind(e, text));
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

        /// <summary>Whether it is this Person's public Event with a quote that nothing cites, so giving it again takes its place.</summary>
        private bool IsLeftBehind(DatedEvent e, Timelines.CitedText text) =>
            e is { Visibility: Visibility.Public, Quote: { } quote } && IsTheirs(e.AgentReaderId) && text.Find(quote, Timelines.Reader.OfAll) is null;

        private DatedEvent? Read(string path, AgentEventPart? part, Concept concept, Timelines.CitedText text)
        {
            if (part?.Visibility is not { } visibility)
            {
                problems.Add(new($"{path}.visibility", $"An Event of \"{concept.Name}\" says nothing of its visibility. Give public or personal."));
                return null;
            }

            if (visibility == Visibility.Personal && !rights.IncludesPersonal)
            {
                problems.Add(new($"{path}.visibility", "This token doesn't include personal text, so it could never see or correct a personal Event. Give a public one, or none."));
                return null;
            }

            // A Passage breaks its lines where a quote of it needn't.
            string? quote = OneLine(part.Quote);
            try
            {
                var made = JourneyImport.EventFrom(part.Name?.Trim(), part.Date?.Trim(), quote, visibility, agent, model, now);
                if (quote is not null && text.Find(quote, reader) is null)
                {
                    problems.Add(new($"{path}.quote",
                        $"This isn't in any Passage that the text of \"{concept.Name}\" cites now and this token may read. Copy it from one, or leave it out."));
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
                    read.Add((i, JourneyImport.EraFrom(part?.Name?.Trim(), part?.Date?.Trim(), concept, agent, model, now)));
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

        private void Refuse(VisibilityChange? why) =>
            refused ??= why switch
            {
                null => null,
                VisibilityChange.OwnerOnly => AgentChange.OwnerOnly,
                _ => AgentChange.PersonalText,
            };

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
