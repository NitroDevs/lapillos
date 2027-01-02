using System.ComponentModel.DataAnnotations.Schema;

namespace Lapillos;

public enum ExplorationStatus { Unexplored, Loading, Reading }

/// <summary>How a Concept came to be on the map, and so whether the reader or the AI thought of it.</summary>
public enum ConceptOrigin
{
    /// <summary>The journey began with it.</summary>
    Start,
    /// <summary>The AI suggested it as a Related Topic.</summary>
    Suggested,
    /// <summary>The reader made it from a whole Section they had asked for.</summary>
    Section,
    /// <summary>The reader made it from words they highlighted.</summary>
    Highlight,
    /// <summary>The reader made it from words in a reply in their Chat. It goes under the Concept it fits best.</summary>
    Chat,
    /// <summary>
    /// A <see cref="LooseTopic"/> a reader named, once a <see cref="Bridge"/> joined it to the map. It is last on its
    /// Bridge, and stays its maker's, whoever asked for the Bridge.
    /// </summary>
    Loose,
    /// <summary>A stone the model put between an explored Concept and a Loose topic, on a <see cref="Bridge"/>.</summary>
    Bridge,
    /// <summary>
    /// An agent added it through the MCP server, with an <see cref="AgentToken"/>. It is its Person's, as the reader's own
    /// topics are.
    /// </summary>
    Agent,
}

/// <summary>
/// Whether a Section or Passage may show on a public link. A Passage from a personal Source is always held back, whatever
/// this says: it can hide more, never show what the Source keeps back.
/// </summary>
public enum Visibility
{
    /// <summary>Shows on a public link, unless its Source is personal.</summary>
    Public,
    /// <summary>
    /// Kept off a public link: a Section is left out with its Passages, and a Passage keeps its title and reference but
    /// not its text.
    /// </summary>
    Personal,
}

public static class Visibilities
{
    /// <summary>
    /// Whether a Passage's text is kept back where personal text is: on a public link, in an export without personal text,
    /// and from an agent whose token doesn't include it.
    /// </summary>
    public static bool KeptBack(this Passage p) =>
        p.Visibility == Visibility.Personal || SourceCatalog.IsPersonal(p.SourceId, p.ItemKey);
}

/// <summary>The agent that wrote a Section through the MCP server, for its Person.</summary>
/// <param name="Name">The name its <see cref="AgentToken"/> was given, such as "Claude Code".</param>
/// <param name="ReaderId">The Person it wrote for. Empty in a file exported for a repository.</param>
/// <param name="Reader">That Person's name when it wrote. Empty in a file exported for a repository.</param>
public record AgentWriter(string Name, Guid? ReaderId, string? Reader);

/// <summary>The way a journey began.</summary>
public enum StartWay
{
    /// <summary>Started on the home screen, from a name, a picture or an item of a Source.</summary>
    Home,
    /// <summary>Started from words in a reply in the Person's Chat at a Concept of another journey.</summary>
    Chat,
    /// <summary>Started from a topic on another journey's map.</summary>
    Topic,
    /// <summary>Started by an agent over the MCP server, with an <see cref="AgentToken"/>.</summary>
    Agent,
    /// <summary>Made from a journey file, by Import in the app or an agent's <c>import_journey</c>.</summary>
    Import,
}

/// <summary>What a journey started on the home screen was started from.</summary>
public enum HomeStart
{
    /// <summary>A name the reader typed.</summary>
    Name,
    /// <summary>A picture, which the AI named.</summary>
    Picture,
    /// <summary>An item of an explorable Source, such as a file in a repository: the Start is tied to it.</summary>
    Item,
}

/// <summary>How a journey began, kept in the database only, never in a journey file.</summary>
/// <param name="From">For <see cref="StartWay.Home"/>, what it was started from.</param>
/// <param name="Agent">
/// For <see cref="StartWay.Agent"/>, and for an import an agent made, the name its <see cref="AgentToken"/> was given.
/// </param>
/// <param name="ImportedAt">For <see cref="StartWay.Import"/>, when it was imported.</param>
/// <param name="ExportedAt">For <see cref="StartWay.Import"/>, when the file says it was exported.</param>
/// <param name="KnowsWhereItCameFrom">
/// For <see cref="StartWay.Topic"/>, whether its Start was written knowing the topic it came from.
/// </param>
public sealed record JourneyBeginning(
    StartWay Way, HomeStart? From = null, string? Agent = null, DateTime? ImportedAt = null, DateTime? ExportedAt = null,
    bool? KnowsWhereItCameFrom = null)
{
    /// <summary>Started on the home screen from a typed name.</summary>
    public static JourneyBeginning Typed { get; } = new(StartWay.Home, HomeStart.Name);
}

/// <summary>How far a <see cref="Bridge"/> may reach, as a range of Hops that <see cref="BridgeSettings"/> sets.</summary>
public enum BridgeReach { Close, Middling, Far }

/// <summary>The broad field a Knowledge Journey belongs to, for finding it again among many.</summary>
public enum Subject
{
    EarthAndSpace, LivingThings, PhysicsAndChemistry, MathsAndComputing, Technology, MindAndBody,
    History, Society, Arts, IdeasAndBeliefs, EverydayLife,
}

/// <summary>What one Source, such as Wikipedia or the reader's Zotero library, gave a Section.</summary>
public enum SourceUse
{
    /// <summary>The journey does not use this Source.</summary>
    Off,
    /// <summary>The text cites at least one of its Passages.</summary>
    Cited,
    /// <summary>The Source was read, but had nothing on this Concept, or nothing the text could use.</summary>
    NothingSuitable,
    /// <summary>The Source could not be reached or answered with an error, so the text was written without it.</summary>
    Unreachable,
    /// <summary>The Source did not answer in time, so the text was written without it.</summary>
    TooSlow,
    /// <summary>The Source had been asked too much lately and said so, so the text was written without it.</summary>
    Limited,
}

/// <summary>Who a journey is shared with, besides its owner. It only ever widens: Private, then Read, then Edit.</summary>
public enum Sharing
{
    /// <summary>Only its owner sees it.</summary>
    Private,
    /// <summary>Every Person can read it, including People invited later.</summary>
    Read,
    /// <summary>Every Person can read it and ask for more, including People invited later. The last write wins.</summary>
    Edit,
}

/// <summary>
/// The map grown from one starting Concept, and the rules for growing it. Load it with
/// <see cref="LapillosDb.FindJourneyAsync"/>, including the text of any Concept that is about to gain a Section.
/// </summary>
public partial class KnowledgeJourney
{
    private const int Tones = 5;
    /// <summary>Opening the same Concept again within this time, by reloading the page for example, is one Visit.</summary>
    private static readonly TimeSpan SameVisit = TimeSpan.FromHours(1);

    public Guid Id { get; private set; }
    /// <summary>The Person it belongs to.</summary>
    public Guid OwnerId { get; private set; }
    public DateTime StartedAt { get; private set; }
    /// <summary>How it began, such as from the home screen, a Chat or an import.</summary>
    public JourneyBeginning Began { get; private set; } = JourneyBeginning.Typed;
    /// <summary>When the content last changed. Opening a Concept does not count.</summary>
    public DateTime UpdatedAt { get; private set; }

    /// <summary>Records that what the journey holds changed now, as a change outside its own methods does.</summary>
    public void Changed(DateTime now) => UpdatedAt = now;
    /// <summary>
    /// The ids of the Sources each Section is written from, in the order the reader chose them, which is the order their
    /// Passages are numbered in. Chosen when the journey starts.
    /// </summary>
    public List<string> Sources { get; private set; } = [];
    /// <summary>Whether Wikipedia is among its Sources.</summary>
    public bool UseWikipedia => Sources.Contains(WikipediaSource.Id);
    /// <summary>Whether the reader's Zotero library is among its Sources.</summary>
    public bool UseZotero => Sources.Contains(ZoteroSource.Id);
    /// <summary>
    /// What its owner wants the journey to help them understand, in their own words, which the AI keeps in mind as it writes
    /// each Section and chooses where to go next. Empty for an organic journey, which goes wherever curiosity leads, as
    /// every journey did before goals. Only the owner sets or changes it, and a change shapes only what is written after it.
    /// </summary>
    public string? Goal { get; private set; }
    /// <summary>Judged by the AI from the starting Concept. Empty until that has been written.</summary>
    public Subject? Subject { get; private set; }
    /// <summary>Who besides its owner may read it, or read it and ask for more. Private until its owner shares it.</summary>
    public Sharing Sharing { get; private set; }
    /// <summary>When it was last shared more widely. Empty while it is private.</summary>
    public DateTime? SharedAt { get; private set; }
    /// <summary>
    /// The public link's token, which shows its public text to anyone who has the link, read-only. Empty while its owner
    /// hasn't turned one on. Stored as it is, unlike sign-in tokens, so that the owner can copy the link again.
    /// </summary>
    public string? PublicToken { get; private set; }
    /// <summary>When the public link was turned on. Empty while it is off.</summary>
    public DateTime? PublicSince { get; private set; }
    /// <summary>
    /// The token of the address the Public list gives out, which shows what the public link shows. It is another than
    /// <see cref="PublicToken"/>, so that taking the journey off the list ends what the list gave out, and leaves the
    /// owner's own link to those they sent it. Empty while it isn't listed, as always with no public link.
    /// </summary>
    public string? ListedToken { get; private set; }
    /// <summary>When its owner put it on the Public list. Empty while it isn't listed.</summary>
    public DateTime? ListedAt { get; private set; }
    /// <summary>
    /// When its owner archived it, which takes it out of the library's main list and keeps everything in it. Empty while it
    /// isn't archived.
    /// </summary>
    public DateTime? ArchivedAt { get; private set; }
    /// <summary>
    /// The Person who locked it for editing, the one who may change it until it is unlocked. Empty while it isn't locked.
    /// <see cref="JourneyLocks"/> takes and releases it, in one statement each, so that two People can't both take it: the
    /// setters are for the database and tests alone.
    /// </summary>
    public Guid? LockedById { get; internal set; }
    /// <summary>When it was locked. Empty while it isn't.</summary>
    public DateTime? LockedAt { get; internal set; }
    /// <summary>When the lock runs out by itself, unless its holder renews it. A lock past this time holds no more.</summary>
    public DateTime? LockedUntil { get; internal set; }
    /// <summary>
    /// Where each Person's reading stopped, one each. <see cref="LapillosDb.FindJourneyAsync"/> loads only the reading
    /// Person's.
    /// </summary>
    public List<JourneyReading> Readings { get; private set; } = [];
    /// <summary>In the order they were added, which sets their order on the map.</summary>
    public List<Concept> Concepts { get; private set; } = [];
    public List<CrossLink> CrossLinks { get; private set; } = [];
    /// <summary>
    /// Where each Person went, in order. <see cref="LapillosDb.FindJourneyAsync"/> loads only the reading Person's latest.
    /// </summary>
    public List<Visit> Visits { get; private set; } = [];
    /// <summary>
    /// Every topic a reader named apart from the map, kept for good: those no Concept points at wait in the tray, and the
    /// rest are on the map, at the end of a <see cref="Bridge"/>.
    /// </summary>
    public List<LooseTopic> LooseTopics { get; private set; } = [];
    /// <summary>Every Bridge on the map, in the order they were made.</summary>
    public List<Bridge> Bridges { get; private set; } = [];
    /// <summary>
    /// The Assets kept with it (ADR 0024), with the Concepts each supports. Loaded only where asked for: the map is loaded
    /// without them.
    /// </summary>
    public List<JourneyAsset> Assets { get; private set; } = [];
    /// <summary>The stretches its Timeline is divided into. Loaded only where asked for.</summary>
    public List<Era> Eras { get; private set; } = [];

    public Concept Root => Concepts.Single(c => c.Parent is null);

    /// <param name="reader">Who started it, by the name of the Person who started it.</param>
    /// <param name="sources">The ids of the Sources to write from, in order.</param>
    /// <param name="anchor">The item of an explorable Source the journey starts from, if it does.</param>
    /// <param name="goal">What the journey is for, already checked with <see cref="GoalFrom"/>. Empty for an organic one.</param>
    /// <param name="began">How it began: from a typed name on the home screen, unless said.</param>
    public static KnowledgeJourney Start(
        string startingConcept, Guid ownerId, DateTime now, IEnumerable<string>? sources = null, string? reader = null,
        ConceptAnchor? anchor = null, string? goal = null, JourneyBeginning? began = null)
    {
        var journey = new KnowledgeJourney
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            StartedAt = now,
            Began = began ?? JourneyBeginning.Typed,
            UpdatedAt = now,
            Sources = [.. (sources ?? []).Distinct()],
            Goal = goal,
        };
        journey.Add(Tidy(startingConcept), "", null, ConceptOrigin.Start, now, reader, ownerId, anchor);
        return journey;
    }

    /// <summary>
    /// A journey that another reader exported, under a new id, to be filled with its Concepts, Cross-links and Visits.
    /// It counts as changed now, so that it shows first among the reader's journeys.
    /// </summary>
    /// <param name="exportedAt">When the file says it was exported.</param>
    /// <param name="agent">The name of the agent's token that imported it, if an agent did.</param>
    public static KnowledgeJourney Imported(
        Guid ownerId, DateTime startedAt, DateTime now, IEnumerable<string> sources, Subject? subject, string? goal = null,
        DateTime? exportedAt = null, string? agent = null) => new()
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            StartedAt = startedAt,
            Began = new(StartWay.Import, Agent: agent, ImportedAt: now, ExportedAt: exportedAt),
            UpdatedAt = now,
            Sources = [.. sources.Distinct()],
            Subject = subject,
            Goal = goal,
        };

    /// <summary>
    /// A goal as the reader typed it, made one line, or empty for none. False when it is longer than
    /// <see cref="MapLimits.Goal"/> or holds a web address, as no line on the map may.
    /// </summary>
    public static bool GoalFrom(string? typed, out string? goal)
    {
        goal = null;
        if (string.IsNullOrWhiteSpace(typed))
        {
            return true;
        }

        goal = MapLimits.Line(typed, MapLimits.Goal);
        return goal is not null;
    }

    /// <summary>
    /// Sets or clears what the journey is for, already checked with <see cref="GoalFrom"/>. What is already written stays as
    /// it is: the goal shapes only what is written from now on. It counts as a change to the journey.
    /// </summary>
    public void SetGoal(string? goal, DateTime now)
    {
        if (Goal != goal)
        {
            Goal = goal;
            UpdatedAt = now;
        }
    }

    /// <summary>
    /// Where to pick up again, without counting as a Visit: for a journey just imported, once it is saved.
    /// </summary>
    public void PickUpAt(Guid personId, Concept concept)
    {
        if (Readings.Find(r => r.PersonId == personId) is { } reading)
        {
            reading.ConceptId = concept.Id;
        }
        else
        {
            Readings.Add(new JourneyReading { PersonId = personId, ConceptId = concept.Id });
        }
    }

    /// <summary>Where this Person's reading stopped, by the Concept's id. Empty until they have opened one.</summary>
    public int? LastReadBy(Guid personId) => Readings.Find(r => r.PersonId == personId)?.ConceptId;

    /// <summary>
    /// Shares it more widely, with every Person. Sharing never narrows, so asking for less than it has now changes nothing.
    /// </summary>
    /// <returns>False when <paramref name="to"/> would share it less than it is shared now.</returns>
    public bool Share(Sharing to, DateTime now)
    {
        if (to < Sharing)
        {
            return false;
        }

        if (to > Sharing)
        {
            Sharing = to;
            SharedAt = now;
        }
        return true;
    }

    /// <summary>Turns the public link on with this token, or keeps the one it has.</summary>
    /// <returns>Whether it was off, and is now on with <paramref name="token"/>.</returns>
    public bool TurnPublicLinkOn(string token, DateTime now)
    {
        if (PublicToken is not null)
        {
            return false;
        }

        PublicToken = token;
        PublicSince = now;
        return true;
    }

    /// <summary>
    /// Turns the public link off, which takes the journey off the Public list too. Its address answers as one never made,
    /// and turning it on again makes a new one.
    /// </summary>
    public void TurnPublicLinkOff()
    {
        PublicToken = null;
        PublicSince = null;
        TakeOffPublicList();
    }

    /// <summary>
    /// Puts it on the Public list, at an address with this token, or keeps the one it has there. Only a journey with a
    /// public link can be listed, and not while it is archived: ask <see cref="PublicToken"/> and <see cref="ArchivedAt"/>
    /// first.
    /// </summary>
    public void PutOnPublicList(string token, DateTime now)
    {
        if (PublicToken is null || ArchivedAt is not null)
        {
            throw new InvalidOperationException("Only a journey with a public link that isn't archived can be listed.");
        }

        if (ListedToken is null)
        {
            ListedToken = token;
            ListedAt = now;
        }
    }

    /// <summary>
    /// Takes it off the Public list. The address the list gave out answers as one never made, and listing it again makes a
    /// new one. The public link stays as it is.
    /// </summary>
    public void TakeOffPublicList()
    {
        ListedToken = null;
        ListedAt = null;
    }

    /// <summary>
    /// Takes it out of the library's main list, into the archived ones. Nothing in it changes, it opens as before, and it
    /// doesn't count as changed. Archiving it again keeps when it was first archived. It goes off the Public list, and its
    /// public link stays.
    /// </summary>
    public void Archive(DateTime now)
    {
        ArchivedAt ??= now;
        TakeOffPublicList();
    }

    /// <summary>Brings it back to the library's main list, where it was, though not to the Public list.</summary>
    public void Unarchive() => ArchivedAt = null;

    public IEnumerable<Concept> ChildrenOf(Concept concept) => Concepts.Where(c => c.Parent == concept);

    /// <summary>
    /// The Concept and every Concept that grows from it, explored or not: what goes when it is deleted. The Concept
    /// comes first.
    /// </summary>
    public List<Concept> BranchOf(Concept concept)
    {
        List<Concept> branch = [concept];
        for (int i = 0; i < branch.Count; i++)
        {
            branch.AddRange(ChildrenOf(branch[i]));
        }

        return branch;
    }

    /// <summary>
    /// Returns the Concept to show for a Related Topic. If its name is already on the map, the topic becomes
    /// a Cross-link to the existing Concept instead of a second copy.
    /// </summary>
    public Concept Resolve(Concept topic, DateTime now)
    {
        if (topic is not { Status: ExplorationStatus.Unexplored, Parent: { } parent })
        {
            return topic;
        }

        if (FindOnMap(topic.Name) is not { } existing || existing == topic)
        {
            return topic;
        }

        // A stone on a Bridge stays, since taking it away would cut off the stones after it, and so does any other topic
        // that something grew from, that others were merged into, or that has pages or Events of its own. The reader is led to the Concept that has its name
        // instead, and it stays Unexplored, as the map can't hold two explored Concepts of one name.
        if (topic.BridgeId is not null || topic.MergedNames.Count > 0 || topic.Pages.Count > 0 || topic.Events.Count > 0 || ChildrenOf(topic).Any())
        {
            return existing;
        }

        // A Section or Highlight that became this topic leads to the existing Concept from now on, in earlier text too.
        foreach (var section in Concepts.SelectMany(c => c.Sections.Concat(c.EarlierSections)))
        {
            if (section.Topic == topic)
            {
                section.Topic = existing;
            }

            foreach (var highlight in section.Highlights.Where(h => h.Topic == topic))
            {
                highlight.Topic = existing;
            }
        }
        MoveLinks(topic, existing);
        foreach (var visit in Visits.Where(v => v.Concept == topic))
        {
            visit.Concept = existing;
        }

        foreach (var reading in Readings.Where(r => r.ConceptId == topic.Id))
        {
            reading.ConceptId = existing.Id;
        }

        Concepts.Remove(topic);
        Link(parent, "also leads to", existing, now);
        UpdatedAt = now;
        return existing;
    }

    /// <param name="question">What the reader asks, for <see cref="RequestKind.Question"/>.</param>
    /// <param name="section">The one Section that matters, for <see cref="RequestKind.OwnTopic"/>.</param>
    /// <param name="highlight">What the reader highlighted, for <see cref="RequestKind.Highlight"/>.</param>
    /// <param name="documents">The PDFs kept with the journey to answer a Question from.</param>
    /// <remarks>
    /// Text written from the journey's PDFs is left out while it is personal, unless what is asked for stays personal too, as
    /// a Chat and another answer from PDFs do: what is written otherwise is public, and could repeat it. No personal text at
    /// all is given to tie merged topics together, as drawing on the text is what that asks for.
    /// </remarks>
    public ConceptRequest RequestFor(
        Concept concept, RequestKind kind, string? question = null, Section? section = null, string? highlight = null,
        IReadOnlyList<DocumentText>? documents = null) => new(
        kind,
        concept.Name,
        [.. PathTo(concept)],
        [.. Concepts.Where(c => c != concept && c.Status != ExplorationStatus.Unexplored).Select(c => c.Name)],
        [.. ChildrenOf(concept).Select(c => c.Name)],
        section?.Text ?? string.Join("\n\n", concept.Sections
            .Where(s => kind == RequestKind.Chat || documents is { Count: > 0 }
                || (kind == RequestKind.TieTogether ? s.Visibility != Visibility.Personal : !s.IsPersonalFromDocuments))
            .Select(s => s.Text)),
        Sources,
        question,
        highlight,
        Anchor: concept.Anchor,
        Scope: ScopeOf(concept),
        Goal: Goal,
        Bridge: kind is RequestKind.Explore or RequestKind.Refresh ? NeighboursOf(concept) : null,
        // The newest first, as only so many are read.
        Pages: concept.Pages.Count == 0 ? null : [.. concept.Pages.OrderByDescending(p => p.AddedAt).Select(p => p.Url)],
        Documents: documents)
        {
            Tied = [.. Concepts.Where(c => c == concept || c.Status != ExplorationStatus.Unexplored || c.Parent == concept)
                .Select(c => c.Anchor).OfType<ConceptAnchor>()],
        };

    /// <summary>
    /// The pages one Section of a Concept is written afresh from: the Concept's own, then those added to the topics that
    /// were made from the Section, or from words highlighted in it. What the reader found out there may be what the Section
    /// couldn't say. Highlights stay with the Version they were made in, so every Version's Section in that place counts,
    /// when it has the same heading: writing afresh keeps that word for word, and bringing a Version back can put another
    /// Section there. An earlier one that a merge moved here has the place it had in the other Concept's text, so it counts
    /// by its heading alone, where only one Section now has that.
    /// Needs the Concept's Sections loaded, with the earlier ones.
    /// </summary>
    /// <returns>Their addresses, the newest first of each, as only so many are read. Null when there are none.</returns>
    public static IReadOnlyList<string>? PagesFor(Concept concept, int position)
    {
        string? heading = ConceptGenerator.HeadingOf(concept.Sections.Find(s => s.Position == position)?.Text);
        bool only = heading is not null && concept.Sections.Count(s => ConceptGenerator.HeadingOf(s.Text) == heading) == 1;
        var ledTo = concept.Sections.Concat(concept.EarlierSections)
            .Where(s => (s.Position == position || only) && ConceptGenerator.HeadingOf(s.Text) == heading)
            .SelectMany(s => s.Highlights.Select(h => h.Topic).Append(s.Topic))
            .OfType<Concept>()
            .Distinct();
        List<string> pages =
        [
            .. concept.Pages.OrderByDescending(p => p.AddedAt)
                .Concat(ledTo.SelectMany(t => t.Pages).OrderByDescending(p => p.AddedAt))
                .Select(p => p.Url).Distinct(StringComparer.Ordinal),
        ];
        return pages.Count == 0 ? null : pages;
    }

    /// <summary>The tie of a Concept, or of its nearest tied ancestor.</summary>
    public static ConceptAnchor? ScopeOf(Concept concept)
    {
        for (var c = concept; c is not null; c = c.Parent)
        {
            if (c.Anchor is { } anchor)
            {
                return anchor;
            }
        }

        return null;
    }

    /// <summary>Adds finished text, with the Passages it cites. The first Section makes the Concept an explored one.</summary>
    /// <param name="provider">The provider of the model that wrote it, when it is known.</param>
    /// <param name="sources">What each Source the journey uses gave the text.</param>
    public void AddSection(
        Concept concept, string text, string model, DateTime now,
        IEnumerable<SectionSource>? sources = null, IEnumerable<Passage>? cited = null, Asset? asset = null, string? provider = null,
        IEnumerable<Asset>? media = null, AgentWriter? agent = null, Visibility visibility = Visibility.Public)
    {
        concept.Sections.Add(new Section(concept.Sections.Count, text, model, now)
        {
            Agent = agent,
            Visibility = visibility,
            Sources = [.. sources ?? []],
            Passages = [.. cited ?? []],
            Asset = asset,
            Media = [.. media ?? []],
            Provider = provider,
            // A Section added to text written afresh, or to text brought back, belongs to that Version.
            Version = concept.Sections.FirstOrDefault()?.Version ?? 1,
        });
        concept.ExploredAt ??= now;
        UpdatedAt = now;
    }

    /// <summary>
    /// Makes text written afresh the Concept's own, one Section for each it had, and keeps the text it had as an earlier
    /// Version that <see cref="Restore"/> can bring back. A Section made into a topic still leads to it. Highlights stay
    /// in the text they were made in. Related Topics, Connections and Cross-links are left as they are.
    /// Needs the Concept's earlier Sections loaded.
    /// </summary>
    /// <returns>The new Version's number, or 0 when the text has gained or lost Sections since it was read.</returns>
    public int Refresh(Concept concept, IReadOnlyList<RewrittenSection> rewritten, DateTime now)
    {
        if (concept.Status != ExplorationStatus.Reading || rewritten.Count != concept.Sections.Count)
        {
            return 0;
        }

        int version = concept.Sections.Concat(concept.EarlierSections).Max(s => s.Version) + 1;
        var earlier = concept.Sections.OrderBy(s => s.Position).ToList();
        // Written again by the app, a Passage it cites once more stays personal if it was. An agent says it of each itself.
        foreach (var part in rewritten.Where(r => r.Agent is null))
        {
            KeepPersonal(earlier, part.Cited);
        }

        SetAside(concept);
        foreach (var (part, position) in rewritten.Select((r, i) => (r, i)))
        {
            concept.Sections.Add(new Section(position, part.Text, part.Model, part.WrittenAt)
            {
                Version = version,
                Agent = part.Agent,
                Visibility = part.Visibility ?? earlier[position].Visibility,
                Provider = part.Provider,
                Sources = [.. part.Sources],
                Passages = [.. part.Cited],
                Asset = part.Asset,
                Media = [.. part.Media ?? []],
                Topic = earlier[position].Topic,
                CarriedFromId = part.CarriedFrom,
            });
        }
        UpdatedAt = now;
        return version;
    }

    /// <summary>
    /// Brings back an earlier Version of a Concept's text, and keeps the text it had as an earlier Version in its turn.
    /// Bringing text back publishes nothing: a Section comes back personal where it counts as personal now
    /// (<see cref="SectionMarks"/>) or the one it takes the place of is, or was where there is none now, and so does a Passage the text it replaces keeps
    /// personal, with every copy of that Section. Needs the Concept's earlier Sections loaded, and all the Passages.
    /// </summary>
    /// <returns>False when the Concept has no such Version.</returns>
    public bool Restore(Concept concept, int version, DateTime now)
    {
        if (concept.Sections.FirstOrDefault()?.Version == version)
        {
            return true;
        }

        var chosen = concept.EarlierSections.Where(s => s.Version == version).ToList();
        if (chosen.Count == 0)
        {
            return false;
        }

        var replaced = concept.Sections.ToList();
        var personal = replaced.Where(s => s.Visibility == Visibility.Personal).Select(s => s.Position).ToHashSet();
        // A place the text has no Section in now, as after bringing back a shorter Version, says what any Version's there does.
        personal.UnionWith(concept.EarlierSections.Where(s => s.Position >= replaced.Count && s.Visibility == Visibility.Personal).Select(s => s.Position));
        var marks = SectionMarks.Of(concept);
        SetAside(concept);
        var copies = SectionCopies.Of([.. concept.EarlierSections.Select(s => (s.Id, s.CarriedFromId))]);
        foreach (var section in chosen)
        {
            bool hidden = personal.Contains(section.Position) || marks.IsPersonal(section.Id);
            foreach (var copy in concept.EarlierSections.Concat(concept.Sections).Where(s => copies.Of(s.Id) == copies.Of(section.Id)))
            {
                copy.Visibility = hidden ? Visibility.Personal : copy.Visibility;
                foreach (var passage in copy.Passages.Where(p => marks.IsPersonal(section.Id, p.Number)))
                {
                    passage.Visibility = Visibility.Personal;
                }

                KeepPersonal(replaced, copy.Passages);
            }

            concept.EarlierSections.Remove(section);
            concept.Sections.Add(section);
        }
        UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// Takes out of a Section the citations a check found its Passages don't support: it is given the same text without
    /// them, and what only they cited goes too, as if the text had never cited it. Needs its Passages loaded.
    /// </summary>
    public void RemoveCitations(Section section, string text, DateTime now)
    {
        section.LoseCitations(text);
        UpdatedAt = now;
    }

    /// <summary>Marks personal each of these Passages that one of the Sections holds as personal.</summary>
    internal static void KeepPersonal(IReadOnlyList<Section> sections, IEnumerable<Passage> passages)
    {
        var personal = sections.SelectMany(s => s.Passages).Where(p => p.Visibility == Visibility.Personal).ToList();
        foreach (var passage in passages.Where(p => personal.Exists(q => q.IsSame(p))))
        {
            passage.Visibility = Visibility.Personal;
        }
    }

    private static void SetAside(Concept concept)
    {
        concept.EarlierSections.AddRange(concept.Sections);
        concept.Sections.Clear();
    }

    /// <summary>Adds what was worked out from a Concept's text.</summary>
    public void Connect(
        Concept concept, string summary, IEnumerable<SuggestedCrossLink> links, IEnumerable<RelatedTopic> topics, DateTime now,
        Subject? subject = null, IEnumerable<string>? otherNames = null)
    {
        if (concept.OtherNames.Count == 0)
        {
            concept.OtherNames.AddRange(otherNames ?? []);
        }

        if (concept.Parent is null)
        {
            Subject ??= subject;
        }

        if (concept.Summary.Length == 0)
        {
            concept.Summary = summary;
        }

        foreach (var link in links)
        {
            if (FindOnMap(link.From) is { } from && FindOnMap(link.To) is { } to)
            {
                Link(from, link.Label, to, now);
            }
        }
        foreach (var topic in topics)
        {
            Add(topic.Name, topic.Why, concept, ConceptOrigin.Suggested, now, anchor: topic.Anchor);
        }

        UpdatedAt = now;
    }

    /// <summary>A Concept an agent adds through the MCP server, under one already on the map, as the Person it writes for.</summary>
    public Concept AddByAgent(
        Concept parent, string name, string why, DateTime now, string? reader, Guid readerId, ConceptAnchor? anchor = null)
    {
        var concept = Add(Tidy(name), why, parent, ConceptOrigin.Agent, now, reader, readerId, anchor);
        UpdatedAt = now;
        return concept;
    }

    /// <summary>A Cross-link an agent adds. Null when the two are already joined, are one, or are parent and child.</summary>
    public CrossLink? LinkByAgent(Concept from, string label, Concept to, DateTime now)
    {
        int before = CrossLinks.Count;
        Link(from, label, to, now);
        if (CrossLinks.Count == before)
        {
            return null;
        }

        UpdatedAt = now;
        return CrossLinks[^1];
    }

    /// <summary>Makes a whole Section a topic, which it leads to for good.</summary>
    /// <param name="reader">Who asked, named on the topic if it is new.</param>
    /// <param name="readerId">The Person who asked, kept on the topic if it is new.</param>
    public Concept MakeTopic(
        Concept concept, Section section, RelatedTopic named, DateTime now, string? reader = null, Guid? readerId = null) =>
        section.Topic ??= TopicNamed(named, concept, ConceptOrigin.Section, now, reader, readerId);

    /// <summary>Makes words from a Chat a topic, under the explored Concept it fits best.</summary>
    /// <param name="reader">Who chatted, named on the topic if it is new.</param>
    /// <param name="readerId">The Person who chatted, kept on the topic if it is new.</param>
    public Concept MakeTopic(Concept under, RelatedTopic named, DateTime now, string? reader = null, Guid? readerId = null) =>
        TopicNamed(named, under, ConceptOrigin.Chat, now, reader, readerId);

    /// <summary>What the same words, highlighted in this Concept before, became.</summary>
    public static Concept? FindHighlighted(Concept concept, string words) =>
        concept.Sections.SelectMany(s => s.Highlights).FirstOrDefault(h => Concept.KeyOf(h.Words) == Concept.KeyOf(words))?.Topic;

    /// <summary>Makes highlighted words a topic, which they lead to for good.</summary>
    /// <param name="start">How many characters of the Section come before them, as <see cref="Highlight.Start"/> counts.</param>
    /// <param name="reader">Who highlighted them, named on the topic if it is new.</param>
    /// <param name="readerId">The Person who highlighted them, kept on the topic if it is new.</param>
    public Concept MakeTopic(
        Concept concept, Section section, string words, int start, RelatedTopic named, DateTime now, string? reader = null,
        Guid? readerId = null)
    {
        var topic = FindHighlighted(concept, words) ?? TopicNamed(named, concept, ConceptOrigin.Highlight, now, reader, readerId);
        if (!section.Highlights.Any(h => h.Start == start && h.Words == words))
        {
            section.Highlights.Add(new Highlight(words, start, now) { Topic = topic, PersonId = readerId });
            UpdatedAt = now;
        }
        return topic;
    }

    /// <summary>
    /// A topic the reader asked for: a Concept already on the map by that name, joined by a Cross-link, or else a
    /// Related Topic of this Concept, which is added unless it is there.
    /// </summary>
    private Concept TopicNamed(RelatedTopic named, Concept concept, ConceptOrigin origin, DateTime now, string? reader, Guid? readerId)
    {
        var known = FindOnMap(named.Name);
        // What this Concept leads to itself comes before a short name's meaning elsewhere on the map, which has to be the only one.
        var own = known is not null ? null
            : ChildrenOf(concept).FirstOrDefault(c => c.NameKey == Concept.KeyOf(named.Name)) ?? FindTitled(named.Name, ChildrenOf(concept));
        if (known is null && own is null && FindTitled(named.Name, Concepts) is { ExploredAt: not null } titled && titled != concept)
        {
            known = titled;
        }

        if (known is not null)
        {
            Link(concept, "also leads to", known, now);
        }

        var topic = known ?? own ?? Add(named.Name, named.Why, concept, origin, now, reader, readerId);
        UpdatedAt = now;
        return topic;
    }

    /// <summary>A Person opens a Concept: a Visit of theirs, and where their reading stopped.</summary>
    public void Open(Concept concept, Guid personId, DateTime now)
    {
        concept.OpenedAt ??= now;
        if (Visits.Where(v => v.PersonId == personId).MaxBy(v => v.At) is not { } last || last.Concept != concept
            || now - last.At > SameVisit)
        {
            Visits.Add(new Visit(now) { Concept = concept, PersonId = personId });
        }

        PickUpAt(personId, concept);
    }

    internal static string Tidy(string name)
    {
        string clean = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length == 0 ? clean : char.ToUpperInvariant(clean[0]) + clean[1..];
    }

    /// <summary>The Concept on the map by this name, of any status, for an agent that would add another.</summary>
    public Concept? Named(string name) => Concepts.FirstOrDefault(c => c.NameKey == Concept.KeyOf(name));

    /// <summary>
    /// The Concept already explored or skipped by this name, or else the one that a Concept of this name was merged into, so
    /// that a topic merged away doesn't come back beside it. Other names don't count: the model gives those, and one may
    /// mean something else here.
    /// </summary>
    /// <remarks>
    /// One that others were merged into may be Unexplored, in a journey imported from a file without its personal text.
    /// </remarks>
    public Concept? FindOnMap(string name)
    {
        string key = Concept.KeyOf(name);
        return Concepts.Find(c => c.Status != ExplorationStatus.Unexplored && c.NameKey == key)
            ?? Concepts.Find(c => c.HoldsNames && c.Keys.Contains(key));
    }

    /// <summary>
    /// The one Concept tied to an item found by search whose title is this name but for its words in brackets, as "Dune" is
    /// "Dune (1984 film)": the title came from the item, and readers and texts use the short name. None when several are.
    /// </summary>
    private static Concept? FindTitled(string name, IEnumerable<Concept> among) =>
        among.Where(c => c.Anchor is { } tie && SourceCatalog.Find(tie.SourceId)?.Roles.Contains(SourceRole.Searchable) == true
            && Concept.KeyOf(Concept.WithoutBrackets(c.Name)) == Concept.KeyOf(name)).ToList() is [var only] ? only : null;

    /// <summary>
    /// The Concept that a topic of this name most likely is, of any status: by <see cref="FindOnMap"/>, then by one waiting
    /// under it, then by an explored one's name or other name with punctuation and a plural aside. For leading a reader to
    /// what is there rather than adding it twice.
    /// </summary>
    public Concept? FindAnyOnMap(string name)
    {
        if ((FindOnMap(name) ?? Named(name) ?? FindTitled(name, Concepts)) is { } known)
        {
            return known;
        }

        string key = BridgePlans.SameKey(name);
        return key.Length == 0 ? null
            : Concepts.Find(c => BridgePlans.SameKey(c.Name) == key)
                ?? Concepts.Find(c => c.ExploredAt is not null && c.OtherNames.Exists(n => BridgePlans.SameKey(n) == key));
    }

    /// <summary>Names from the root down to the parent.</summary>
    private static IEnumerable<string> PathTo(Concept concept)
    {
        var names = new Stack<string>();
        for (var c = concept.Parent; c is not null; c = c.Parent)
        {
            names.Push(c.Name);
        }

        return names;
    }

    /// <summary>Apply the checked tree in parent order before the journey is saved.</summary>
    public void AddPlannedConcepts(IEnumerable<PlannedConcept> concepts, DateTime now)
    {
        var parents = new Dictionary<string, Concept>(StringComparer.OrdinalIgnoreCase) { [Root.Name] = Root };
        foreach (var item in concepts)
        {
            parents.Add(item.Name, Add(item.Name, item.Why, parents[item.Parent], ConceptOrigin.Suggested, now));
        }
    }

    /// <summary>Adds a Concept proposed once the planned ones were written, and accepted by the reader.</summary>
    public Concept AddPlanned(Concept parent, string name, string why, DateTime now)
    {
        UpdatedAt = now;
        return Add(name, why, parent, ConceptOrigin.Suggested, now);
    }

    /// <summary>
    /// Joins two explored Concepts by name with a relationship found across the map. Nothing changes when either isn't
    /// explored, the label isn't one short line, or the two are joined already.
    /// </summary>
    public void LinkPlanned(string? from, string? label, string? to, DateTime now)
    {
        if (from is not null && to is not null && MapLimits.Line(label, MapLimits.Label) is { Length: > 0 } line
            && FindOnMap(from) is { ExploredAt: not null } one && FindOnMap(to) is { ExploredAt: not null } other)
        {
            Link(one, line, other, now);
            UpdatedAt = now;
        }
    }

    private Concept Add(
        string name, string why, Concept? parent, ConceptOrigin origin, DateTime now, string? reader = null, Guid? readerId = null,
        ConceptAnchor? anchor = null, Bridge? bridge = null, string? hopLabel = null, LooseTopic? loose = null)
    {
        // Each child of the root starts a branch: branches alternate sides, and share one stone colour.
        bool startsBranch = parent is { Parent: null };
        var siblings = startsBranch ? ChildrenOf(parent!).ToList() : [];
        int onRight = siblings.Count(c => c.Side == 1);
        var concept = new Concept(name, why, now)
        {
            Parent = parent,
            Origin = origin,
            Side = startsBranch ? (onRight <= siblings.Count - onRight ? 1 : -1) : parent?.Side ?? 1,
            Tone = startsBranch ? (siblings.Count % Tones) + 1 : parent?.Tone ?? 0,
            Reader = Concept.IsReaders(origin) ? reader : null,
            ReaderId = Concept.IsReaders(origin) ? readerId : null,
            AnchorSourceId = anchor?.SourceId,
            AnchorKey = anchor?.ItemKey,
            BridgeId = bridge?.Id,
            HopLabel = hopLabel,
            LooseTopicId = loose?.Id,
        };
        Concepts.Add(concept);
        return concept;
    }

    /// <summary>Joins two Concepts unless a Connection or another Cross-link already does.</summary>
    private void Link(Concept from, string label, Concept to, DateTime now)
    {
        bool joined = CrossLinks.Any(l => (l.From == from && l.To == to) || (l.From == to && l.To == from));
        if (joined || from == to || from.Parent == to || to.Parent == from)
        {
            return;
        }

        CrossLinks.Add(new CrossLink(label, now) { From = from, To = to });
    }
}

/// <summary>An Unexplored Concept is a Related Topic: it has a name and a reason, but no text.</summary>
public class Concept(string name, string why, DateTime suggestedAt)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public string Name { get; private set; } = name;
    /// <summary>What makes two names the same Concept.</summary>
    public string NameKey { get; private set; } = KeyOf(name);
    public string Why { get; private set; } = why;
    /// <summary>Set once, but for merging Concepts, which moves what grew from the one that goes.</summary>
    public Concept? Parent { get; internal set; }
    public ConceptOrigin Origin { get; internal set; }
    /// <summary>Which side of the root this branch grows on: 1 is right, -1 is left.</summary>
    public int Side { get; internal set; }
    /// <summary>Stone colour, shared by everything on one main branch. 0 is the root.</summary>
    public int Tone { get; internal set; }
    public string Summary { get; set; } = "";
    /// <summary>
    /// Other names people know it by, such as a synonym, an older name or an abbreviation, which the model gives with
    /// its summary. Search finds the Concept by them too.
    /// </summary>
    public List<string> OtherNames { get; init; } = [];
    /// <summary>
    /// The names of the Concepts merged into it, the latest first. A topic by one of them is this one
    /// (<see cref="KnowledgeJourney.FindOnMap"/>), which another name doesn't say.
    /// </summary>
    public List<string> MergedNames { get; init; } = [];
    /// <summary>What a name's <see cref="KeyOf"/> may be to mean this Concept: its own, or one merged into it.</summary>
    public IEnumerable<string> Keys => MergedNames.Select(KeyOf).Prepend(NameKey);
    /// <summary>
    /// Whether its <see cref="Keys"/> mean it and no other Concept: it is explored, or others were merged into it. A mere
    /// suggestion shares its name with any other.
    /// </summary>
    public bool HoldsNames => ExploredAt is not null || MergedNames.Count > 0;
    /// <summary>
    /// The reader who thought of it, for a Concept that is <see cref="IsReaders">the reader's</see>. Empty when nothing
    /// named them, or when the AI suggested it.
    /// </summary>
    public string? Reader { get; internal set; }
    /// <summary>
    /// The Person who thought of it, beside <see cref="Reader"/>. Empty when the AI suggested it, and in a journey imported
    /// from a file, which keeps only the names.
    /// </summary>
    public Guid? ReaderId { get; internal set; }
    /// <summary>
    /// The explorable Source whose item it is tied to, such as a project or a dependency in a repository, by the Source's
    /// id. Empty for a Concept tied to nothing, which most are.
    /// </summary>
    public string? AnchorSourceId { get; internal set; }
    /// <summary>The item it is tied to, as that Source knows it.</summary>
    public string? AnchorKey { get; internal set; }
    /// <summary>
    /// The <see cref="Bridge"/> it is on, for a stone the model put there and for the Loose topic at its end. Empty for
    /// every other Concept.
    /// </summary>
    public Guid? BridgeId { get; init; }
    /// <summary>
    /// On a Bridge, the label of the Hop that leads here from its parent, so that "parent, label, this" reads as a true
    /// sentence.
    /// </summary>
    public string? HopLabel { get; init; }
    public bool? WikipediaLinked { get; set; }
    public HopEvidence? HopEvidence { get; set; }
    /// <summary>The <see cref="LooseTopic"/> it is, once a Bridge joined it to the map. Empty for every other Concept.</summary>
    public Guid? LooseTopicId { get; init; }

    [NotMapped]
    public ConceptAnchor? Anchor => AnchorSourceId is { } source && AnchorKey is { } key ? new(source, key) : null;

    /// <summary>The first is the original text; each "Tell me more" and each question adds one.</summary>
    public List<Section> Sections { get; private set; } = [];
    /// <summary>
    /// The text it had before it was written afresh, one <see cref="Section.Version"/> after another, any of which can be
    /// brought back. Not loaded unless asked for.
    /// </summary>
    public List<Section> EarlierSections { get; private set; } = [];
    /// <summary>Web pages readers added to it, read again for whatever is written here.</summary>
    public List<LinkedPage> Pages { get; private set; } = [];
    /// <summary>What its text dates, for the journey's Timeline.</summary>
    public List<DatedEvent> Events { get; private set; } = [];
    public DateTime SuggestedAt { get; private set; } = suggestedAt;
    public DateTime? ExploredAt { get; set; }
    /// <summary>Empty until the reader has opened it, for Concepts explored in the background.</summary>
    public DateTime? OpenedAt { get; set; }

    /// <summary>True while a request for it is running. Never saved, so a restart ends it.</summary>
    [NotMapped]
    public bool IsWriting { get; set; }

    public ExplorationStatus Status =>
        ExploredAt is not null ? ExplorationStatus.Reading
        : IsWriting ? ExplorationStatus.Loading
        : ExplorationStatus.Unexplored;

    public static string KeyOf(string name) => name.Trim().ToLowerInvariant();

    /// <summary>A title without the words in brackets at its end that tell it from its namesakes: "Dune" for "Dune (1984 film)".</summary>
    public static string WithoutBrackets(string title) =>
        title.EndsWith(')') && title.LastIndexOf(" (", StringComparison.Ordinal) is var bracket and > 0 ? title[..bracket] : title;

    /// <summary>What is left out stays as it is.</summary>
    public void Revise(string? name, string? why, string? summary)
    {
        if (name is not null)
        {
            Name = name;
            NameKey = KeyOf(name);
        }

        Why = why ?? Why;
        Summary = summary ?? Summary;
    }

    /// <summary>Whether the reader, rather than the AI, thought of a Concept that came to the map this way.</summary>
    public static bool IsReaders(ConceptOrigin origin) => origin is not (ConceptOrigin.Suggested or ConceptOrigin.Bridge);
}

/// <summary>One piece of a Concept's text, written in one go.</summary>
public class Section(int position, string text, string model, DateTime writtenAt)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public int Position { get; private set; } = position;
    public string Text { get; private set; } = text;
    /// <summary>Which AI model wrote it.</summary>
    public string Model { get; private set; } = model;
    /// <summary>The provider of that model, such as Anthropic. Empty when it isn't known.</summary>
    public string? Provider { get; init; }
    /// <summary>
    /// Which of its Concept's texts it belongs to: 1 for the text first written, and one more each time it is written
    /// afresh.
    /// </summary>
    public int Version { get; init; } = 1;
    public DateTime WrittenAt { get; private set; } = writtenAt;
    /// <summary>What each Source the journey used gave it. A Source it didn't use isn't here, and counts as Off.</summary>
    public List<SectionSource> Sources { get; init; } = [];
    /// <summary>What Wikipedia gave it.</summary>
    public SourceUse Wikipedia => Sources.UseOf(WikipediaSource.Id);
    /// <summary>What the reader's Zotero library gave it.</summary>
    public SourceUse Zotero => Sources.UseOf(ZoteroSource.Id);
    /// <summary>The Passages the text cites, by their numbers in it. Only these are kept.</summary>
    public List<Passage> Passages { get; init; } = [];
    public Asset? Asset { get; set; }
    /// <summary>The most sound, film and documents one Section keeps.</summary>
    public const int MostMedia = 3;
    /// <summary>Sound, film and documents that go with its text, besides its picture, in its Source's order.</summary>
    public List<Asset> Media { get; init; } = [];
    /// <summary>In the order they were made.</summary>
    public List<Highlight> Highlights { get; private set; } = [];
    /// <summary>The Concept it was made into, so that it always leads to the same one. Empty until the reader asks.</summary>
    public Concept? Topic { get; set; }
    /// <summary>Personal keeps it off a public link, with its Passages.</summary>
    public Visibility Visibility { get; set; }

    /// <summary>Whether it was written from PDFs kept with the journey, whether or not its text cites them.</summary>
    public bool DrawsOnDocuments => Sources.Exists(s => s.SourceId == SuppliedDocuments.Id);

    /// <summary>Whether it was written from the journey's PDFs, and its owner hasn't made it public.</summary>
    public bool IsPersonalFromDocuments => Visibility == Visibility.Personal && DrawsOnDocuments;

    /// <summary>
    /// The Section of the Concept's earlier text that this one is, carried unchanged into a new Version beside one written
    /// again (issue 91), so that what was kept from it, such as a Diagram, is found from this one too. Empty for text
    /// written, imported or written afresh. Not a foreign key: it is only ever looked for among the Concept's own Sections.
    /// </summary>
    public int? CarriedFromId { get; init; }
    /// <summary>The agent that wrote it, when <see cref="Model"/> is what the agent said it was. Empty for the app's model.</summary>
    public AgentWriter? Agent
    {
        get => AgentName is null ? null : new(AgentName, AgentReaderId, AgentReader);
        init
        {
            AgentName = value?.Name;
            AgentReaderId = value?.ReaderId;
            AgentReader = value?.Reader;
        }
    }

    /// <summary>
    /// Makes this its text, the same without some of its citations. The Passages it no longer cites go, a Source left with
    /// none counts as having nothing suitable, and a picture or media of an item it no longer cites goes with it.
    /// </summary>
    internal void LoseCitations(string text)
    {
        var numbers = CitationFilter.NumbersIn(Text);
        numbers.ExceptWith(CitationFilter.NumbersIn(text));
        var lost = Passages.Where(p => numbers.Contains(p.Number)).ToList();
        Text = text;
        Passages.RemoveAll(lost.Contains);
        foreach (var source in Sources.Where(s => s.Use == SourceUse.Cited && lost.Exists(p => p.SourceId == s.SourceId)
            && !Passages.Exists(p => p.SourceId == s.SourceId)))
        {
            source.Use = SourceUse.NothingSuitable;
        }

        bool Lost(Asset asset) => lost.Exists(p => p.SourceId == asset.SourceId && p.Title == asset.Title)
            && !Passages.Exists(p => p.SourceId == asset.SourceId && p.Title == asset.Title);
        Asset = Asset is { } picture && Lost(picture) ? null : Asset;
        Media.RemoveAll(Lost);
    }

    internal string? AgentName { get; private set; }
    internal Guid? AgentReaderId { get; private set; }
    internal string? AgentReader { get; private set; }
}

/// <summary>One Section of a Concept's text, written afresh but not yet saved.</summary>
/// <param name="CarriedFrom">The Section this one is, unchanged, when it is carried into the new Version as it was.</param>
public record RewrittenSection(
    string Text, string Model, string? Provider, DateTime WrittenAt, IReadOnlyList<SectionSource> Sources,
    IReadOnlyList<Passage> Cited, Asset? Asset, IReadOnlyList<Asset>? Media = null, AgentWriter? Agent = null,
    Visibility? Visibility = null, int? CarriedFrom = null)
{
    /// <summary>A Section as it is, to keep beside one written afresh, with copies of what it holds.</summary>
    public static RewrittenSection Kept(Section s) => new(
        s.Text, s.Model, s.Provider, s.WrittenAt, [.. s.Sources.Select(x => x with { })], [.. s.Passages.OrderBy(p => p.Number).Select(p => p.Numbered(p.Number))],
        s.Asset?.Copy(), [.. s.Media.Select(m => m.Copy())], s.Agent, s.Visibility, s.Id);
}

/// <summary>What one Source gave one Section.</summary>
/// <param name="SourceId">The Source's id, as in <see cref="SourceManifest.Id"/>.</param>
public record SectionSource(string SourceId, SourceUse Use)
{
    public SourceUse Use { get; set; } = Use;
}

public static class SectionSources
{
    /// <summary>What a Source gave, or Off when it wasn't used.</summary>
    public static SourceUse UseOf(this IEnumerable<SectionSource> sources, string sourceId) =>
        sources.FirstOrDefault(s => s.SourceId == sourceId)?.Use ?? SourceUse.Off;
}

/// <summary>What an Asset is, so that the web app knows how to show it.</summary>
public enum AssetKind
{
    /// <summary>A picture, shown in the page.</summary>
    Image,
    /// <summary>Sound, played in the page.</summary>
    Audio,
    /// <summary>Film, played in the page.</summary>
    Video,
    /// <summary>A document such as a PDF, opened in a tab of its own.</summary>
    Document,
    /// <summary>
    /// A Diagram kept with a journey as an Asset, defined by its Mermaid text, which the web app shows through the server's
    /// preview.
    /// </summary>
    Diagram,
    /// <summary>
    /// A place kept with a journey as an Asset, defined by a <see cref="MapDefinition"/>, which the web app opens in Google
    /// Maps by a link the server builds. Not the journey's own map of Concepts.
    /// </summary>
    Map,
}

/// <summary>Which kinds of <see cref="JourneyAsset"/> have a file on the server's disk.</summary>
public static class AssetKinds
{
    /// <summary>
    /// Those that are a definition, whole in their row and in every export: no file is kept, backed up, missing or named by a
    /// reference. For a query, which can't call <see cref="HasFile"/>.
    /// </summary>
    public static readonly AssetKind[] Defined = [AssetKind.Diagram, AssetKind.Map];

    public static bool HasFile(this AssetKind kind) => !Defined.Contains(kind);
}

/// <summary>
/// The main image of what a Section draws on, such as a Wikipedia article's, or sound, film or a document that goes with
/// it. The file itself is never stored: its address is on a host its Source declares in its manifest.
/// </summary>
/// <param name="title">What it is the image of, such as the article's title. Shown as the first cited Passage's title.</param>
/// <param name="key">What its Source knows it by, such as a Wikipedia image's file name.</param>
/// <param name="author">As its file page names them. Empty when it names nobody.</param>
public class Asset(string title, string key, string url, int width, int height, string? author, string licence)
{
    /// <summary>The Source it comes from.</summary>
    public string SourceId { get; init; } = WikipediaSource.Id;
    public AssetKind Kind { get; init; } = AssetKind.Image;
    /// <summary>The file's type, such as <c>audio/ogg</c>, as its Source names it. Null when it named none.</summary>
    public string? MediaType { get; init; }
    public string Title { get; private set; } = title;
    public string Key { get; private set; } = key;
    public string Url { get; private set; } = url;
    public int Width { get; private set; } = width;
    public int Height { get; private set; } = height;
    public string? Author { get; private set; } = author;
    public string Licence { get; private set; } = licence;

    public Asset Copy() => new(Title, Key, Url, Width, Height, Author, Licence) { SourceId = SourceId, Kind = Kind, MediaType = MediaType };
}

/// <summary>Words the reader selected in a Section, and the Concept they lead to.</summary>
/// <param name="words">As they read on screen, on one line and without citations.</param>
public class Highlight(string words, int start, DateTime createdAt)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public string Words { get; private set; } = words;
    /// <summary>How many characters of the Section come before them on screen, not counting spaces or citations.</summary>
    public int Start { get; private set; } = start;
    public DateTime CreatedAt { get; private set; } = createdAt;
    public Concept Topic { get; set; } = null!;
    /// <summary>The Person who highlighted them. Empty for a Highlight imported from a journey file, which says no one.</summary>
    public Guid? PersonId { get; init; }
}

/// <summary>One time a Person opened a Concept.</summary>
public class Visit(DateTime at)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public Concept Concept { get; internal set; } = null!;
    /// <summary>Who opened it.</summary>
    public Guid PersonId { get; init; }
    public DateTime At { get; private set; } = at;
}

/// <summary>Where one Person's reading of a journey stopped, to pick up there again.</summary>
public class JourneyReading
{
    public Guid PersonId { get; init; }
    /// <summary>The Concept they last opened, by its id.</summary>
    public int ConceptId { get; set; }
}

/// <summary>Joins two explored Concepts that are not parent and child. Reads as "From label To".</summary>
public class CrossLink(string label, DateTime createdAt)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    public Concept From { get; internal set; } = null!;
    public Concept To { get; internal set; } = null!;
    public string Label { get; private set; } = label;
    public DateTime CreatedAt { get; private set; } = createdAt;
}

/// <summary>
/// A numbered piece of a Source, given to the model before it writes. The model cites it by number, and a Section keeps
/// the Passages it cites, so that a citation can always show what it rests on. Any Source fills the same fields: what
/// each means for each Source is in docs/sources.md.
/// </summary>
/// <param name="locator">
/// Exactly which version of the item was read: a Wikipedia revision, a Zotero item's version, a page's date. Empty when the
/// Source has none.
/// </param>
public class Passage(int number, string title, string? heading, string text, string? locator, DateTime retrievedAt)
{
#pragma warning disable S1144 // EF Core sets it.
    public int Id { get; private set; }
#pragma warning restore S1144
    /// <summary>Counts from 1 within the Section that cites it.</summary>
    public int Number { get; private set; } = number;
    /// <summary>The Source it comes from, by its id.</summary>
    public required string SourceId { get; init; }
    /// <summary>The Wikipedia article it comes from, the title of the Zotero item, or the documentation page's title.</summary>
    public string Title { get; private set; } = title;
    /// <summary>Calls it what its item is called now.</summary>
    public void Retitle(string title) => Title = title;
    /// <summary>
    /// The part of the item it comes from: the article's or page's section, empty for the introduction. For Zotero,
    /// "Abstract", "Full text" (from a PDF) or "Web page" (from a saved page).
    /// </summary>
    public string? Heading { get; private set; } = heading;
    /// <summary>Empty only in a journey imported from a file that left the text of the reader's own Sources out.</summary>
    public string Text { get; private set; } = text;
    public string? Locator { get; private set; } = locator;
    public DateTime RetrievedAt { get; private set; } = retrievedAt;
    /// <summary>What the Source knows the item by: a Zotero item's key, or a documentation page's path.</summary>
    public string? ItemKey { get; init; }
    /// <summary>Who wrote the item, when, and where it was published, such as "Smith and Jones, 2024 · Nature".</summary>
    public string? Byline { get; init; }
    /// <summary>A short handle to cite it by, such as a Zotero item's Better BibTeX key, <c>smith2024concrete</c>.</summary>
    public string? Handle { get; init; }
    public Presentation Presentation { get; init; }
    /// <summary>
    /// Personal keeps its text off a public link and out of an export without personal text. A Passage from a personal
    /// Source is held back whatever this says.
    /// </summary>
    public Visibility Visibility { get; set; }
    /// <summary>
    /// Its text is an agent's own words for what the item says, as the agent said when it cited it, rather than an excerpt.
    /// </summary>
    public bool Paraphrased { get; init; }

    /// <summary>
    /// Whether another Passage is the same text of the same item, wherever it is cited. A Source that gives its items no
    /// key, as Wikipedia, knows them by title.
    /// </summary>
    public bool IsSame(Passage other) =>
        SourceId == other.SourceId && ItemKey == other.ItemKey && Text == other.Text && (ItemKey is not null || Title == other.Title);

    /// <summary>The same Passage under another number, for when two Sources' Passages are given to the model together.</summary>
    public Passage Numbered(int number) => new(number, Title, Heading, Text, Locator, RetrievedAt)
    {
        SourceId = SourceId,
        ItemKey = ItemKey,
        Byline = Byline,
        Handle = Handle,
        Presentation = Presentation,
        Visibility = Visibility,
        Paraphrased = Paraphrased,
    };

    /// <summary>The same Passage of an item known by another key, as a journey's own PDF is once imported.</summary>
    public Passage Keyed(string? itemKey) => new(Number, Title, Heading, Text, Locator, RetrievedAt)
    {
        SourceId = SourceId,
        ItemKey = itemKey,
        Byline = Byline,
        Handle = Handle,
        Presentation = Presentation,
        Visibility = Visibility,
        Paraphrased = Paraphrased,
    };

    /// <summary>The same Passage with its text left out, for an export that keeps the reader's own Sources' text back.</summary>
    public Passage WithoutText() => new(Number, Title, Heading, "", Locator, RetrievedAt)
    {
        SourceId = SourceId,
        ItemKey = ItemKey,
        Byline = Byline,
        Handle = Handle,
        Presentation = Presentation,
        Visibility = Visibility,
        Paraphrased = Paraphrased,
    };
}
