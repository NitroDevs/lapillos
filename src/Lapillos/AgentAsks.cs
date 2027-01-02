using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>Where an <see cref="Ask"/> is. The first two are open, and the rest are how it ended.</summary>
public enum AskState { Waiting, Taken, Done, Declined, Failed, Cancelled, Expired }

/// <summary>
/// Something a Person asked their own agent for in the app, instead of the in-app model (ADR 0043). An agent takes it,
/// writes with the tools it has, and says how it went.
/// </summary>
public class Ask
{
    /// <summary>The <see cref="Kind"/> that has one Concept's text written.</summary>
    public const string Explore = "explore";
    public const string More = "tellMeMore";
    public const string Topics = "moreTopics";
    public const string Question = "question";

    /// <summary>The <see cref="Kind"/> that has a whole Section made a topic of its own, and that topic's text written (ADR 0046).</summary>
    public const string OwnTopic = "ownTopic";

    /// <summary>As <see cref="OwnTopic"/>, for words highlighted in a Section.</summary>
    public const string Highlight = "highlight";

    /// <summary>The <see cref="Kind"/> that has a Concept's whole text written afresh, whoever wrote it.</summary>
    public const string Refresh = "refresh";

    /// <summary>The <see cref="Kind"/> that has one Section added on how a Concept bears on those a merge joined it to.</summary>
    public const string Tie = "tieTogether";

    /// <summary>The <see cref="Kind"/> that has Concepts given their Events, and a journey its Eras (ADR 0044).</summary>
    public const string Dates = "dates";

    /// <summary>The <see cref="Kind"/> that has a <see cref="Lapillos.Bridge"/> built (ADR 0048).</summary>
    public const string Bridge = "bridge";

    /// <summary>The <see cref="Kind"/> that has each stone of a Bridge on the map that has no text yet written, in order (ADR 0048).</summary>
    public const string WriteBridge = "writeBridge";
    public const int MaxKind = 20;

    /// <summary>The longest <see cref="Note"/>.</summary>
    public const int MaxNote = 200;

    public Guid Id { get; init; }

    /// <summary>
    /// Its place among its Person's asks, which an MCP Events cursor counts from. It only goes up, also once later asks
    /// are forgotten, and an ask that waits again gets a new one.
    /// </summary>
    public long Seq { get; set; }
    public Guid PersonId { get; init; }
    /// <summary>What was asked for.</summary>
    public string Kind { get; init; } = Explore;
    public Guid JourneyId { get; init; }

    /// <summary>
    /// The Concepts it is about: for <see cref="Dates"/> those to date, where none means the whole journey, for
    /// <see cref="Bridge"/> where it starts, if that was chosen, and the Concept it ends on, if it does, for
    /// <see cref="WriteBridge"/> the stones that had no text, in order, and for any other the one that was pressed, with those a
    /// merge joined it to after it for <see cref="Tie"/> and <see cref="Refresh"/>. Not kept as rows that point at Concepts, as whether each is still on the map is looked up when
    /// the ask is taken.
    /// </summary>
    public List<int> ConceptIds { get; init; } = [];
    /// <summary>The reader's own words for a Question, the journey's words they highlighted for <see cref="Highlight"/>, and the steer for <see cref="Bridge"/>.</summary>
    public string? Words { get; init; }
    /// <summary>The PDFs chosen for a Question.</summary>
    public List<Guid>? Documents { get; init; }
    /// <summary>When the agent first added a Section or Related Topic for this Ask, or said what it read for <see cref="Dates"/>.</summary>
    public DateTime? WrittenAt { get; set; }

    /// <summary>The Section to make a topic of, or that holds the highlighted words. It may be gone once the ask is taken.</summary>
    public int? SectionId { get; init; }

    /// <summary>Where in that Section the highlighted words start, as <see cref="Highlight.Start"/> counts.</summary>
    public int? Start { get; init; }

    /// <summary>The Concept the Section or words lead to, once the agent named it. The agent writes its text next.</summary>
    public int? TopicId { get; set; }

    /// <summary>The Loose topic a Bridge is to end on. Empty for one between two Concepts.</summary>
    public Guid? LooseTopicId { get; init; }

    /// <summary>How far a Bridge may reach.</summary>
    public BridgeReach? Reach { get; init; }

    /// <summary>The Bridge that the new one replaces once it is saved. It may be gone once the ask is taken.</summary>
    public Guid? ReplacingId { get; init; }

    /// <summary>The Bridge the agent built, or the one to write.</summary>
    public Guid? BridgeId { get; set; }
    public AskState State { get; set; }
    public DateTime AskedAt { get; init; }

    /// <summary>When it last began to wait. Only a waiting ask runs out.</summary>
    public DateTime WaitingSince { get; set; }

    /// <summary>The token of the agent that took it. Empty again once that token is revoked.</summary>
    public Guid? TokenId { get; set; }

    /// <summary>That token's name, as the app shows who is writing.</summary>
    public string? By { get; set; }

    /// <summary>How it is going, or went, in the agent's words.</summary>
    public string? Note { get; set; }

    /// <summary>How many are done, <see cref="Of"/> how many, when the agent says.</summary>
    public int? Done { get; set; }
    public int? Of { get; set; }

    /// <summary>When the agent that took it last said, or wrote, something for it.</summary>
    public DateTime? HeardAt { get; set; }
    public DateTime? EndedAt { get; set; }

    public bool IsOpen => State is AskState.Waiting or AskState.Taken;

    /// <summary>Whether it has a topic made of part of a Concept's text.</summary>
    public bool MakesTopic => Kind is OwnTopic or Highlight;

    /// <summary>Whether both are for a Bridge to the same Loose topic, or between the same two Concepts, either way round.</summary>
    public bool BridgesAs(Ask other) => Kind == Bridge && other.Kind == Bridge && JourneyId == other.JourneyId
        && (LooseTopicId is { } loose ? other.LooseTopicId == loose : other.LooseTopicId is null && ConceptIds.ToHashSet().SetEquals(other.ConceptIds));

    /// <summary>Whether it has this Concept's first text written.</summary>
    public bool Explores(int conceptId) =>
        Kind is Explore or WriteBridge ? ConceptIds.Contains(conceptId) : MakesTopic && TopicId == conceptId;

    /// <summary>Whether asking for the other would be asking for this again.</summary>
    public bool IsSameAs(Ask other) => JourneyId == other.JourneyId
        // A topic being written for a Section, a Highlight or a whole Bridge is being explored.
        && ((other.Kind == Explore && (MakesTopic || Kind == WriteBridge) && Explores(other.ConceptIds[0]))
            // The rest of a Bridge is written once, however many of its stones have their text since.
            || (Kind == WriteBridge && other.Kind == WriteBridge && BridgeId == other.BridgeId)
            // The whole text is written afresh once, whatever a merge has joined the Concept to since.
            || (Kind == Refresh && other.Kind == Refresh && ConceptIds[0] == other.ConceptIds[0])
            // One at a time, as for the in-app model: a second would only be refused by what the first puts on the map.
            || BridgesAs(other)
            || (Kind == other.Kind && ConceptIds.ToHashSet().SetEquals(other.ConceptIds)
                // The first is the one pressed, but for dates, which are for all of them alike.
                && (Kind == Dates || ConceptIds[0] == other.ConceptIds[0])
                && Words == other.Words && (Documents ?? []).SequenceEqual(other.Documents ?? [])
                && SectionId == other.SectionId && Start == other.Start));
}

public static class AskModel
{
    public static void Configure(ModelBuilder model) => model.Entity<Ask>(ask =>
    {
        ask.ToTable("Asks");
        ask.Property(a => a.Id).ValueGeneratedNever();
        ask.Property(a => a.Kind).HasMaxLength(Ask.MaxKind);
        ask.Property(a => a.State).HasConversion<string>().HasMaxLength(10);
        ask.Property(a => a.By).HasMaxLength(AgentTokenLimits.MaxName);
        ask.Property(a => a.Note).HasMaxLength(Ask.MaxNote);
        ask.Property(a => a.Reach).HasConversion<string>().HasMaxLength(10);
        ask.HasOne<Person>().WithMany().HasForeignKey(a => a.PersonId).OnDelete(DeleteBehavior.Cascade);
        ask.HasOne<KnowledgeJourney>().WithMany().HasForeignKey(a => a.JourneyId).OnDelete(DeleteBehavior.Cascade);
        ask.HasOne<AgentToken>().WithMany().HasForeignKey(a => a.TokenId).OnDelete(DeleteBehavior.SetNull);
    });
}

/// <summary>So many done of so many, such as Concepts.</summary>
public record AskProgress(int Done, int Of);

/// <summary>An ask, as the app shows it.</summary>
public record AskView(
    Guid Id, string Kind, Guid JourneyId, IReadOnlyList<string> ConceptIds, AskState State, string? By, string? Note,
    AskProgress? Progress, DateTime AskedAt, string? Question, string? Highlight, string? TopicId, BridgeAskView? Bridge)
{
    public static AskView Of(Ask ask) => new(
        ask.Id, ask.Kind, ask.JourneyId, [.. ask.ConceptIds.Select(View.Id)], ask.State, ask.By, ask.Note,
        ask is { Done: { } done, Of: { } of } ? new(done, of) : null, ask.AskedAt,
        ask.Kind == Ask.Question ? ask.Words : null, ask.Kind == Ask.Highlight ? ask.Words : null,
        ask.TopicId is { } topic ? View.Id(topic) : null,
        ask.Kind is Ask.Bridge or Ask.WriteBridge ? new(ask.LooseTopicId, ask.Reach ?? BridgeReach.Middling, ask.Words, ask.ReplacingId, ask.BridgeId) : null);
}

/// <summary>The Bridge an ask is for. Its Concepts are the ask's.</summary>
/// <param name="LooseTopicId">Empty for a Bridge between two Concepts.</param>
/// <param name="Why">The reader's steer, if they gave one.</param>
/// <param name="Replacing">The Bridge the new one replaces.</param>
/// <param name="BridgeId">The one the agent built, once it has, or the one to write.</param>
public record BridgeAskView(Guid? LooseTopicId, BridgeReach Reach, string? Why, Guid? Replacing, Guid? BridgeId);

/// <summary>What is asked for beside its kind and Concepts.</summary>
/// <param name="Words">For a Question or a Highlight, and the steer for a Bridge.</param>
/// <param name="Documents">For a Question.</param>
/// <param name="SectionId">For a topic made of a Section or a Highlight.</param>
/// <param name="Start">For a Highlight.</param>
/// <param name="LooseTopicId">For a Bridge to a Loose topic.</param>
/// <param name="Reach">For a Bridge.</param>
/// <param name="ReplacingId">For a Bridge in place of one there is.</param>
/// <param name="BridgeId">For a Bridge to write.</param>
public record AskDetails(
    string? Words = null, IReadOnlyList<Guid>? Documents = null, int? SectionId = null, int? Start = null,
    Guid? LooseTopicId = null, BridgeReach? Reach = null, Guid? ReplacingId = null, Guid? BridgeId = null);

/// <summary>A Person's open asks and those that ended in the last hour, oldest first.</summary>
/// <param name="Listening">Whether an agent of theirs is listening for asks, or was a moment ago.</param>
public record AsksView(bool Listening, IReadOnlyList<AskView> Asks);

/// <summary>Why an ask was refused, as the api answers it.</summary>
public static class AskCodes
{
    /// <summary>409: the Concept has text already, or is being written now.</summary>
    public const string AlreadyExplored = "alreadyExplored";

    /// <summary>429: the Person has as many open asks as they may.</summary>
    public const string TooManyAsks = "tooManyAsks";

    /// <summary>409: the ask isn't this agent's to finish: it was cancelled, ran out, or another agent has it.</summary>
    public const string AskNotYours = "askNotYours";

    /// <summary>409: the ask was to be finished as done, and its Concept has no text yet.</summary>
    public const string NothingWritten = "nothingWritten";

    /// <summary>409: none of the Concepts to date has text.</summary>
    public const string NothingToDate = "nothingToDate";

    /// <summary>409: all text was read for dates, and nothing calls for another look at the Eras.</summary>
    public const string DatesUpToDate = "datesUpToDate";

    /// <summary>409: no stone of the Bridge is left to write.</summary>
    public const string NothingToWrite = "nothingToWrite";

    /// <summary>409: a stone before this one on the Bridge has no text yet.</summary>
    public const string NotYet = "notYet";

    /// <summary>409: an agent has an open ask to date the journey, so the in-app model doesn't start to.</summary>
    public const string DatesAsked = "datesAsked";

    /// <summary>409: the ask is for dates, and text or a Concept was to be added for it.</summary>
    public const string AskForDates = "askForDates";

    /// <summary>409: the Section or words lead to a topic already, which the app shows without asking anyone.</summary>
    public const string AlreadyTopic = "alreadyTopic";

    /// <summary>409: the Concept is joined to none of those it was to be tied together with, or has no room for a Section.</summary>
    public const string NothingToTie = "nothingToTie";

    /// <summary>409: the write isn't one the ask is for.</summary>
    public const string WrongAsk = "wrongAsk";

    /// <summary>409: the Concept's text isn't the one that was read, or no longer has the Section asked about.</summary>
    public const string TextChanged = "textChanged";

    /// <summary>409: the Bridge can't join the map as it is, and other Hops could. The ask stays open.</summary>
    public const string BridgeUnfit = "bridgeUnfit";

    /// <summary>409: an end of the Bridge has gone or is joined already, so the ask is closed.</summary>
    public const string BridgeImpossible = "bridgeImpossible";
}

/// <summary>
/// The queue of asks (ADR 0043). Each Person has their own, and nothing here answers for another's. Agents hear of it
/// through <see cref="AgentEvents"/> and <see cref="AgentAskTools"/>. One change is made at a time, so that no two agents
/// take the same ask: only one server uses the database.
/// </summary>
public sealed class AgentAsks(IServiceScopeFactory scopes, TimeProvider time) : IDisposable
{
    /// <summary>How many asks a Person may have open, so that a stuck button can't spend their agent's plan.</summary>
    public const int MostOpen = 10;

    /// <summary>
    /// How long an ask may wait, so that a new chat doesn't start on yesterday's clicks. One an agent has taken never runs
    /// out, however long the work. Ended ones are kept as long, for the app to say how they went.
    /// </summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromHours(1);

    /// <summary>How long an agent that took an ask may be quiet about it before it waits for one again.</summary>
    public static readonly TimeSpan Quiet = TimeSpan.FromMinutes(10);

    /// <summary>How long after an agent last listened it still counts as listening, as it may be between two calls.</summary>
    public static readonly TimeSpan ListeningFor = TimeSpan.FromSeconds(60);

    /// <summary>How many ended asks are kept for a Person, the newest: asking and cancelling over and over adds no more.</summary>
    public const int MostEnded = 20;

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, (int Now, DateTime Last)> listeners = [];
    private long last;
    /// <summary>For each Person someone waits on, what the next change to an ask of theirs completes.</summary>
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> changes = [];

    /// <summary>Asks the Person's own agents for something. While an ask for the same is open, asking again gives that one.</summary>
    /// <returns>Nothing when the Person has <see cref="MostOpen"/> open already.</returns>
    public Task<Ask?> AddAsync(Guid personId, string kind, Guid journeyId, IReadOnlyCollection<int> conceptIds, CancellationToken ct = default,
        AskDetails? details = null) =>
        WithAsync(personId, (db, mine, now) =>
        {
            var open = mine.Where(a => a.IsOpen).ToList();
            var ask = new Ask
            {
                Id = Guid.CreateVersion7(new DateTimeOffset(now)),
                PersonId = personId,
                Kind = kind,
                JourneyId = journeyId,
                ConceptIds = [.. conceptIds],
                Words = details?.Words,
                Documents = details?.Documents?.ToList(),
                SectionId = details?.SectionId,
                Start = details?.Start,
                LooseTopicId = details?.LooseTopicId,
                Reach = details?.Reach,
                ReplacingId = details?.ReplacingId,
                BridgeId = details?.BridgeId,
                AskedAt = now,
                WaitingSince = now,
            };
            if (open.Find(a => a.IsSameAs(ask)) is { } same)
            {
                return same;
            }

            if (open.Count >= MostOpen)
            {
                return null;
            }

            ask.Seq = Next(mine, now);
            db.Asks.Add(ask);
            return ask;
        }, ct);

    public Task<AsksView> OfAsync(Guid personId, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) => new AsksView(
            listeners.TryGetValue(personId, out var heard) && (heard.Now > 0 || now - heard.Last < ListeningFor),
            [.. mine.OrderBy(a => a.AskedAt).Select(AskView.Of)]), ct);

    public Task<Ask?> FindAsync(Guid personId, Guid id, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, _) => mine.Find(a => a.Id == id), ct);

    /// <summary>Whether the Person has an open ask for this Bridge's stones to be written.</summary>
    public Task<bool> IsToWriteAsync(Guid personId, Guid bridgeId, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, _) => mine.Exists(a => a.IsOpen && a.Kind == Ask.WriteBridge && a.BridgeId == bridgeId), ct);

    /// <summary>The one of these Concepts that another open ask of the Person's has the agent explore, if any.</summary>
    public Task<int?> ExploringAsync(Guid personId, Guid journeyId, IReadOnlyCollection<int> conceptIds, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, _) =>
        {
            var explores = mine.Where(a => a.IsOpen && a.Kind != Ask.WriteBridge && a.JourneyId == journeyId).ToList();
            return conceptIds.Where(c => explores.Exists(a => a.Explores(c))).Select(c => (int?)c).FirstOrDefault();
        }, ct);

    /// <summary>Whether anyone's ask of a kind is open for a journey. One whose Person hasn't been back to see it run out isn't.</summary>
    public async Task<bool> IsOpenAsync(Guid journeyId, string kind, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var since = time.GetUtcNow().UtcDateTime - Lasts;
        return await scope.ServiceProvider.GetRequiredService<LapillosDb>().Asks.AnyAsync(a => a.JourneyId == journeyId && a.Kind == kind
            && ((a.State == AskState.Waiting && a.WaitingSince > since) || (a.State == AskState.Taken && a.HeardAt > since)), ct);
    }

    /// <summary>The Person's asks that wait and came after a place in the queue, and what completes when one of theirs changes.</summary>
    public async Task<(IReadOnlyList<Ask> Waiting, Task Changed)> WaitingAfterAsync(Guid personId, long after, CancellationToken ct = default)
    {
        // Before looking, so that a change meanwhile isn't missed.
        var next = changes.GetOrAdd(personId, _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        return (await WithAsync(
            personId, (_, mine, _) => mine.Where(a => a.State == AskState.Waiting && a.Seq > after).OrderBy(a => a.Seq).ToList(), ct), next);
    }

    /// <summary>Gives a waiting ask to an agent: the one named, or the first. No other agent gets it after that.</summary>
    public Task<Ask?> TakeAsync(Guid personId, Guid tokenId, string by, Guid? id = null, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) =>
        {
            var ask = mine.Where(a => a.State == AskState.Waiting && (id is null || a.Id == id)).MinBy(a => a.Seq);
            if (ask is not null)
            {
                (ask.State, ask.TokenId, ask.By, ask.HeardAt) = (AskState.Taken, tokenId, by, now);
            }

            return ask;
        }, ct);

    /// <summary>An agent took an ask and never got it, as its call ended first: it waits again, with what is left of its hour.</summary>
    public Task<Ask?> PutBackAsync(Guid personId, Guid tokenId, Guid id, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) =>
        {
            var ask = Held(mine, tokenId, id);
            if (ask is not null)
            {
                WaitAgain(ask, mine, now);
            }

            return ask;
        }, ct);

    /// <summary>
    /// The agent that took an ask is still at work on it, and says how far it is if it likes. Nothing when it isn't that
    /// agent's, or no longer, or is about another journey than the one given.
    /// </summary>
    public Task<Ask?> ReportAsync(
        Guid personId, Guid tokenId, Guid id, AskProgress? progress = null, string? note = null, Guid? journeyId = null, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) =>
        {
            var ask = Held(mine, tokenId, id);
            if (ask is null || (journeyId is not null && ask.JourneyId != journeyId))
            {
                return null;
            }

            ask.HeardAt = now;
            ask.Note = note ?? ask.Note;
            if (progress is not null)
            {
                (ask.Done, ask.Of) = (progress.Done, progress.Of);
            }

            return ask;
        }, ct);

    /// <summary>Ends an ask as the agent that took it says. Nothing when it isn't that agent's, or no longer.</summary>
    public Task<Ask?> FinishAsync(Guid personId, Guid tokenId, Guid id, AskState outcome, string? note, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) => Held(mine, tokenId, id) is { } ask ? End(ask, outcome, note, now) : null, ct);

    /// <summary>Ends an open ask of the Person's: they cancelled it, or it can't be done any more. Nothing when it isn't open.</summary>
    public Task<Ask?> EndAsync(Guid personId, Guid id, AskState outcome, string? note = null, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) => mine.Find(a => a.Id == id && a.IsOpen) is { } ask ? End(ask, outcome, note, now) : null, ct);

    /// <summary>The Person's agent listens for asks until what this gives is disposed.</summary>
    public IDisposable Listen(Guid personId)
    {
        Count(1);
        return new Listener(() => Count(-1));

        void Count(int by) => listeners.AddOrUpdate(
            personId, _ => (Math.Max(by, 0), time.GetUtcNow().UtcDateTime), (_, was) => (was.Now + by, time.GetUtcNow().UtcDateTime));
    }

    /// <summary>
    /// The place an MCP Events cursor stands for. Without one it is now. One this server can't have given is the start of
    /// the queue, and asks may have been missed.
    /// </summary>
    public Task<(long After, bool Truncated)> PlaceAsync(Guid personId, string? cursor, CancellationToken ct = default) =>
        WithAsync(personId, (_, mine, now) =>
        {
            long newest = Math.Max(Math.Max(last, Milliseconds(now)), mine.Count > 0 ? mine.Max(a => a.Seq) : 0);
            last = newest;
            return cursor is null ? (newest, false)
                : long.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out long at) && at <= newest ? (at, false)
                : (0, true);
        }, ct);

    public static string Cursor(long at) => at.ToString(CultureInfo.InvariantCulture);

    public void Dispose() => gate.Dispose();

    /// <summary>
    /// Does something with the Person's asks, once those that ran out, went quiet or ended long ago are seen to, saves
    /// what changed and lets whoever waits know.
    /// </summary>
    private async Task<T> WithAsync<T>(Guid personId, Func<LapillosDb, List<Ask>, DateTime, T> act, CancellationToken ct)
    {
        try
        {
            return await OnceAsync(personId, act, ct);
        }
        catch (DbUpdateException)
        {
            // The journey or the token of an ask went at that moment, as neither is deleted through here. Look again.
            return await OnceAsync(personId, act, ct);
        }
    }

    private async Task<T> OnceAsync<T>(Guid personId, Func<LapillosDb, List<Ask>, DateTime, T> act, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
            var now = time.GetUtcNow().UtcDateTime;
            var mine = await db.Asks.Where(a => a.PersonId == personId).ToListAsync(ct);
            Tidy(db, mine, now);
            var result = act(db, mine, now);
            if (await db.SaveChangesAsync(ct) > 0 && changes.TryRemove(personId, out var waited))
            {
                waited.TrySetResult();
            }

            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Lets waiting asks run out, puts back those whose agent went quiet or lost its token, and forgets those that ended long ago.</summary>
    private void Tidy(LapillosDb db, List<Ask> mine, DateTime now)
    {
        foreach (var ask in mine.Where(a => a.EndedAt is not null).OrderByDescending(a => a.EndedAt)
            .Where((a, i) => i >= MostEnded || now - a.EndedAt >= Lasts).ToList())
        {
            db.Asks.Remove(ask);
            mine.Remove(ask);
        }

        foreach (var ask in mine)
        {
            if (ask.State == AskState.Waiting && now - ask.WaitingSince >= Lasts)
            {
                End(ask, AskState.Expired, null, now);
            }
            else if (ask.State == AskState.Taken && (ask.TokenId is null || now - ask.HeardAt >= Quiet))
            {
                // Its hour starts over, or it would run out at once.
                ask.WaitingSince = now;
                WaitAgain(ask, mine, now);
            }
        }
    }

    /// <summary>It is news again to whoever listens.</summary>
    private void WaitAgain(Ask ask, List<Ask> mine, DateTime now)
    {
        (ask.State, ask.Seq) = (AskState.Waiting, Next(mine, now));
        (ask.TokenId, ask.By, ask.Note, ask.Done, ask.Of, ask.HeardAt) = (null, null, null, null, null, null);
    }

    private static Ask? Held(List<Ask> mine, Guid tokenId, Guid id) =>
        mine.Find(a => a.Id == id && a.State == AskState.Taken && a.TokenId == tokenId);

    private static Ask End(Ask ask, AskState outcome, string? note, DateTime now)
    {
        (ask.State, ask.Note, ask.EndedAt) = (outcome, note, now);
        return ask;
    }

    /// <summary>
    /// The next place in the queue: the time, or one more than the last. Counting rows would give an old place again once
    /// they are forgotten, and an agent listening from after it would never hear of the ask.
    /// </summary>
    private long Next(List<Ask> mine, DateTime now) =>
        last = Math.Max(Math.Max(last, mine.Count > 0 ? mine.Max(a => a.Seq) : 0) + 1, Milliseconds(now));

    private static long Milliseconds(DateTime now) => new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private sealed class Listener(Action stop) : IDisposable
    {
        private int stopped;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref stopped, 1) == 0)
            {
                stop();
            }
        }
    }
}

/// <summary>What to find dates for.</summary>
/// <param name="ConceptIds">The whole journey, when empty or left out.</param>
public record AskDatesRequest(IReadOnlyList<string?>? ConceptIds = null);

/// <summary>What an agent does with a journey's Eras, asked to find its dates.</summary>
public enum ErasToAsk
{
    /// <summary>Leaves them as they are.</summary>
    Leave,
    /// <summary>Gives some, as there are none.</summary>
    Give,
    /// <summary>Looks at them again if it adds an Event.</summary>
    ReviseIfAdded,
    /// <summary>Looks at them again, as an Event was added or corrected since.</summary>
    Revise,
}

/// <summary>What is left to find dates in for a Person's agent, by the same record as for the app's own model (ADR 0049).</summary>
/// <param name="Concepts">Those with text that wasn't read before, each with its Sections to read.</param>
public sealed record DatesToAsk(IReadOnlyList<(Concept Concept, IReadOnlyList<int> Sections)> Concepts, ErasToAsk Eras)
{
    public bool IsNothing => Concepts.Count == 0 && Eras is ErasToAsk.Leave or ErasToAsk.ReviseIfAdded;

    /// <param name="asked">The Concepts to date. The whole journey, when empty.</param>
    /// <param name="personId">Whose agent it is: it may only replace Eras that Person may.</param>
    public static DatesToAsk Of(KnowledgeJourney journey, JourneyPlan plan, TextsNow texts, IReadOnlyCollection<int> asked, Guid personId)
    {
        var record = plan.State.Dating ?? DatingRecord.Unwanted;
        // As a press would find it, which reads Concepts that have Events too.
        var pressed = plan.State with { Dating = record.Pressed(plan.IsDone) };
        var unread = texts.Unread(record.Read);
        List<(Concept, IReadOnlyList<int>)> left =
            [.. journey.Undated(pressed, texts).Where(c => asked.Count == 0 || asked.Contains(c.Id)).Select(c => (c, unread(c)))];
        bool hasNews = JourneyDating.HasNewsForEras(journey, record);
        bool mayReplace = journey.OwnerId == personId || journey.Eras.TrueForAll(e => e.AgentReaderId == personId);
        return new(left, asked.Count > 0 || !mayReplace || (left.Count == 0 && !hasNews) || journey.DividesLater(pressed) ? ErasToAsk.Leave
            : journey.Eras.Count == 0 ? ErasToAsk.Give
            : hasNews ? ErasToAsk.Revise : ErasToAsk.ReviseIfAdded);
    }
}

/// <summary>A Bridge to ask for: to a Loose topic, or between two explored Concepts.</summary>
/// <param name="LooseTopic">The Loose topic it ends on. Left out for one between two Concepts.</param>
/// <param name="From">The explored Concept it starts from, such as <c>c12</c>. For a Loose topic the agent picks when it is left out.</param>
/// <param name="To">The explored Concept it ends on. Left out for a Loose topic.</param>
/// <param name="Reach">How far it may reach: <c>close</c>, <c>middling</c> (the default) or <c>far</c>.</param>
/// <param name="Why">Between two Concepts, the way the reader would like it to go.</param>
/// <param name="Replacing">The Bridge between the same ends to replace: Try another or Reach further.</param>
public record AskBridgeRequest(
    Guid? LooseTopic, string? From, string? To, [property: JsonConverter(typeof(CamelCaseEnum<BridgeReach>))] BridgeReach? Reach,
    string? Why, Guid? Replacing);

/// <summary>The app's own routes for asks, all 404 while <see cref="McpSettings.Asks"/> is off.</summary>
public static class AskEndpoints
{
    /// <param name="Kind">Any but <see cref="Ask.Dates"/>, <see cref="Ask.Bridge"/> and <see cref="Ask.WriteBridge"/>. Each of the others is only for the kinds that <see cref="Ask"/> says.</param>
    /// <param name="Section">The position of the Section, for <see cref="Ask.OwnTopic"/> and <see cref="Ask.Highlight"/>.</param>
    /// <param name="Joined">The Concepts a merge joined it to, for <see cref="Ask.Tie"/>, and for <see cref="Ask.Refresh"/> after one.</param>
    public record AgentRequest(
        string Kind, string? Question = null, IReadOnlyList<Guid>? Documents = null, int? Section = null, string? Highlight = null,
        int? Start = null, IReadOnlyList<string?>? Joined = null)
    {
        /// <summary>Whether it says what its kind needs, and nothing that is for another.</summary>
        public bool IsWhole =>
            (Kind is Ask.Explore or Ask.More or Ask.Topics or Ask.Question or Ask.OwnTopic or Ask.Highlight or Ask.Refresh or Ask.Tie)
            && Kind == Ask.Question == (Question is not null) && (Kind == Ask.Question || Documents is null)
            && (Kind is Ask.OwnTopic or Ask.Highlight) == (Section is not null)
            && Kind == Ask.Highlight == (Highlight is not null) && Kind == Ask.Highlight == (Start is not null)
            && (Kind == Ask.Tie ? Joined is not null : Kind == Ask.Refresh || Joined is null);
    }

    public static void MapAsks(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/journeys/{id:guid}/concepts/{conceptId}/askAgent", async (
            Guid id, string conceptId, AgentRequest? body, AgentAsks asks, JourneyWriter writer, CurrentPerson me,
            LapillosDb db, DocumentTexts texts, CancellationToken ct) =>
        {
            var request = body ?? new(Ask.Explore);
            string? words = (request.Question ?? request.Highlight) is { } said ? JourneyEndpoints.OnOneLine(said) : null;
            if (!request.IsWhole || request.Start < 0 || words is { Length: 0 }
                || words?.Length > (request.Kind == Ask.Question ? JourneyEndpoints.MaxQuestion : JourneyEndpoints.MaxHighlight))
            {
                return Results.BadRequest();
            }

            var documents = request.Documents?.Distinct().ToList();
            if (documents is { Count: > 0 })
            {
                var (_, refused) = await JourneyEndpoints.ChosenAsync(db, texts, id, documents, ct);
                if (refused is { } problem)
                {
                    return SignIn.Problem(problem.Status, problem.Code, problem.Message);
                }
            }

            int pressed = JourneyEndpoints.IdOf(conceptId);
            var journey = await writer.FindAsync(id, me.Id, request.Kind == Ask.Explore ? null : pressed);
            if (journey?.Concepts.Find(c => c.Id == pressed) is not { } concept)
            {
                return Results.NotFound();
            }

            var section = request.Section is { } position ? concept.Sections.Find(s => s.Position == position) : null;
            var joined = (request.Joined ?? []).Take(JourneyEndpoints.MostJoined).Select(JourneyEndpoints.IdOf)
                .Where(c => c != pressed && journey.LinksTo(concept, [c]).Count > 0).Distinct().ToList();
            return WhyNot(request, journey, concept, section, words, joined) is { } not
                ? SignIn.Problem(StatusCodes.Status409Conflict, not.Code, not.Message)
                : await AskAsync(asks, me.Id, request.Kind, id, [pressed, .. joined], new(words, documents, section?.Id, request.Start), ct);
        }).AddEndpointFilter(RefuseWhileOff).RequireJourney(JourneyAccess.Edit);

        app.MapPost("/api/journeys/{id:guid}/askDates", async (
            Guid id, AskDatesRequest? request, AgentAsks asks, JourneyWriter writer, CurrentPerson me, CancellationToken ct) =>
        {
            var concepts = (request?.ConceptIds ?? []).Select(c => JourneyEndpoints.IdOf(c ?? "")).Distinct().ToList();
            return await writer.FindForDatesAsync(id, me.Id) is not var (journey, plan, texts)
                || concepts.Exists(c => !journey.Concepts.Exists(on => on.Id == c)) ? Results.NotFound()
                : !ToDate(journey, concepts).Any() ? SignIn.Problem(StatusCodes.Status409Conflict, AskCodes.NothingToDate,
                    "There is no text to find dates in yet. Explore a topic first.")
                : DatesToAsk.Of(journey, plan, texts, concepts, me.Id).IsNothing ? SignIn.Problem(StatusCodes.Status409Conflict, AskCodes.DatesUpToDate,
                    "Dates are up to date. There is no new text to read.")
                : await AskAsync(asks, me.Id, Ask.Dates, id, concepts, null, ct);
        }).AddEndpointFilter(RefuseWhileOff).RequireJourney(JourneyAccess.Edit);

        app.MapPost("/api/journeys/{id:guid}/askBridge", async (
            Guid id, AskBridgeRequest request, AgentAsks asks, JourneyWriter writer, CurrentPerson me, CancellationToken ct) =>
        {
            if ((request.LooseTopic is null) == (request.To is null) || (request.LooseTopic is not null && request.Why is not null))
            {
                return Results.BadRequest();
            }

            if (BridgeEndpoints.Steer(request.Why, out string? why) is { } invalid)
            {
                return invalid;
            }

            // An id that can't be read is 0, which is no Concept's.
            int? from = request.From is { } f ? JourneyEndpoints.IdOf(f) : null;
            var order = new BridgeWish(
                request.Reach ?? BridgeReach.Middling, request.LooseTopic, from ?? (request.LooseTopic is null ? 0 : null),
                request.To is { } t ? JourneyEndpoints.IdOf(t) : null, why, request.Replacing);
            var found = await writer.MayBridgeAsync(id, me.Id, order);
            if (found.Refused is { } refused)
            {
                return BridgeEndpoints.Refused(refused, found.OnMap?.Id, found.Loose?.Name);
            }

            List<int> ends = [.. new[] { found.From?.Id, found.To?.Id }.OfType<int>()];
            return await AskAsync(asks, me.Id, Ask.Bridge, id, ends,
                new(found.Why, LooseTopicId: order.LooseTopicId, Reach: order.Reach, ReplacingId: order.ReplacingId), ct);
        }).AddEndpointFilter(RefuseWhileOff).RequireJourney(JourneyAccess.Edit);

        app.MapPost("/api/journeys/{id:guid}/bridges/{bridgeId:guid}/askWrite", async (
            Guid id, Guid bridgeId, AgentAsks asks, JourneyWriter writer, CurrentPerson me, CancellationToken ct) =>
        {
            var journey = await writer.FindAsync(id, me.Id);
            if (journey?.Bridges.Find(b => b.Id == bridgeId) is not { } bridge)
            {
                return Results.NotFound();
            }

            if (bridge.IsWriting)
            {
                return BridgeEndpoints.Refused(BridgeRefusal.Writing);
            }

            var stones = ToWrite(journey, bridge).ToList();
            // Two asks for one stone could each add its text, as both would be the same agent's.
            if (await asks.ExploringAsync(me.Id, id, [.. stones.Select(s => s.Id)], ct) is { } exploring)
            {
                return SignIn.Problem(StatusCodes.Status409Conflict, JourneyAccessCodes.ConceptBusy,
                    $"Your agent is asked to explore \u201c{stones.Find(s => s.Id == exploring)!.Name}\u201d already. Wait for that, or cancel it.");
            }

            return stones.Count == 0
                ? SignIn.Problem(StatusCodes.Status409Conflict, AskCodes.NothingToWrite, "Every topic of this bridge is explored on the map already.")
                : stones.Exists(s => s.IsWriting) ? BridgeEndpoints.Refused(BridgeRefusal.Busy)
                : await AskAsync(asks, me.Id, Ask.WriteBridge, id, [.. stones.Select(s => s.Id)], new(Reach: bridge.Reach, BridgeId: bridge.Id), ct);
        }).AddEndpointFilter(RefuseWhileOff).RequireJourney(JourneyAccess.Edit);

        var mine = app.MapGroup("/api/me/asks").AddEndpointFilter(RefuseWhileOff);
        mine.MapGet("", async (AgentAsks asks, CurrentPerson me, CancellationToken ct) => Results.Json(await asks.OfAsync(me.Id, ct), SignIn.Json));
        mine.MapDelete("{askId:guid}", async (Guid askId, AgentAsks asks, CurrentPerson me, CancellationToken ct) =>
            // One that ended a moment before is as good as cancelled.
            await asks.EndAsync(me.Id, askId, AskState.Cancelled, ct: ct) is null && await asks.FindAsync(me.Id, askId, ct) is null
                ? Results.NotFound()
                : Results.NoContent());
    }

    /// <summary>Why what the Person pressed can't be asked for as the journey is now, if it can't.</summary>
    private static (string Code, string Message)? WhyNot(
        AgentRequest request, KnowledgeJourney journey, Concept concept, Section? section, string? words, List<int> joined) => request.Kind switch
        {
            Ask.Explore when AlreadyThere(journey, concept) is { } existing =>
                (BridgeCodes.AlreadyOnMap, $"\u201c{existing.Name}\u201d is on the map already."),
            Ask.Explore when concept.Status != ExplorationStatus.Unexplored =>
                (AskCodes.AlreadyExplored, "This has its text already, or it is being written now."),
            Ask.Explore => null,
            _ when concept.Status != ExplorationStatus.Reading => ("notReading", "Explore this topic first."),
            Ask.OwnTopic or Ask.Highlight when section is null => (AskCodes.TextChanged, "The text has changed. Choose the part again."),
            Ask.OwnTopic or Ask.Highlight when TopicOf(concept, section, words) is { } topic =>
                (AskCodes.AlreadyTopic, $"This leads to \u201c{topic.Name}\u201d already."),
            Ask.Tie when joined.Count == 0 => (AskCodes.NothingToTie, "It is joined to none of those topics, so there is nothing to tie together."),
            Ask.Tie when concept.Sections.Count >= JourneyWriter.MostSections => (AskCodes.NothingToTie, "This topic has as many Sections as it may."),
            _ => null,
        };

    /// <summary>What a Section, or words highlighted in it, lead to already.</summary>
    public static Concept? TopicOf(Concept concept, Section section, string? words) =>
        words is null ? section.Topic : KnowledgeJourney.FindHighlighted(concept, words);

    private static async Task<IResult> AskAsync(AgentAsks asks, Guid personId, string kind, Guid journeyId,
        IReadOnlyCollection<int> concepts, AskDetails? details, CancellationToken ct)
    {
        try
        {
            var ask = await asks.AddAsync(personId, kind, journeyId, concepts, ct, details);
            if (ask is { Kind: Ask.Bridge } && !(ask.ConceptIds.SequenceEqual(concepts) && ask.Words == details?.Words
                && ask.Reach == details?.Reach && ask.ReplacingId == details?.ReplacingId))
            {
                // The open one is for a Bridge here, but not the one pressed.
                return BridgeEndpoints.Refused(BridgeRefusal.Bridging);
            }

            return ask is not null
                ? Results.Json(AskView.Of(ask), SignIn.Json)
                : SignIn.Problem(StatusCodes.Status429TooManyRequests, AskCodes.TooManyAsks,
                    $"Your agent has {AgentAsks.MostOpen} asks open, as many as it may. Wait for one, or cancel one.");
        }
        catch (DbUpdateException)
        {
            // The journey was deleted at that moment.
            return Results.NotFound();
        }
    }

    /// <summary>The Concepts an ask for dates is about that have text to find them in.</summary>
    /// <param name="asked">Every one on the map, when empty.</param>
    public static IEnumerable<Concept> ToDate(KnowledgeJourney journey, IReadOnlyCollection<int> asked) =>
        journey.Concepts.Where(c => c.ExploredAt is not null && (asked.Count == 0 || asked.Contains(c.Id)));

    /// <summary>
    /// A Bridge's stones with no text yet, in order. One whose name is another explored Concept's can't be written, as the
    /// map can't hold both explored.
    /// </summary>
    public static IEnumerable<Concept> ToWrite(KnowledgeJourney journey, Bridge bridge) =>
        journey.StonesOf(bridge).Where(s => s.ExploredAt is null && AlreadyThere(journey, s) is null);

    /// <summary>What an ask to write a Bridge has left to write, in order, or nothing at all once that Bridge is off the map.</summary>
    public static List<Concept>? ToWrite(KnowledgeJourney journey, Ask ask) =>
        journey.Bridges.Find(b => b.Id == ask.BridgeId) is { } bridge
            ? [.. ToWrite(journey, bridge).Where(s => ask.ConceptIds.Contains(s.Id))]
            : null;

    /// <summary>The other Concept that has a topic's name, where the map can't hold both explored.</summary>
    public static Concept? AlreadyThere(KnowledgeJourney journey, Concept topic) =>
        topic.Status == ExplorationStatus.Unexplored && journey.FindOnMap(topic.Name) is { } existing && existing != topic ? existing : null;

    private static ValueTask<object?> RefuseWhileOff(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.RequestServices.GetRequiredService<McpSettings>().Asks
            ? next(context)
            : ValueTask.FromResult<object?>(Results.NotFound());
}
