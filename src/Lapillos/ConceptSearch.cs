using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>An explored Concept that matches a search.</summary>
/// <param name="Excerpt">A piece of its text, with each matching word between the characters
/// <see cref="ConceptSearch.MatchStart"/> and <see cref="ConceptSearch.MatchEnd"/>.</param>
/// <param name="Route">Names from the root of its journey down to its parent. Empty for a root.</param>
/// <param name="Whose"><c>mine</c> for the Person's own journey, <c>shared</c> for another Person's shared with everyone.</param>
/// <param name="Owner">Whose journey it is.</param>
/// <param name="Archived">True when it is the reader's own journey and they archived it: archived journeys are searched too.</param>
/// <param name="AlsoCalled">The Concept's other name that matched, when one did, to say why it was found.</param>
public record SearchResult(
    Guid JourneyId, string JourneyName, string ConceptId, string Name, string Excerpt, IReadOnlyList<string> Route,
    DateTime ExploredAt, [property: JsonConverter(typeof(CamelCaseEnum<Whose>))] Whose Whose = Whose.Mine, OwnerView? Owner = null,
    bool Archived = false, string? AlsoCalled = null);

/// <summary>
/// Keyword search across a Person's own Knowledge Journeys and those other People shared with everyone, with SQLite's FTS5.
/// </summary>
public static class ConceptSearch
{
    public const char MatchStart = '\u0002';
    public const char MatchEnd = '\u0003';
    private const int Limit = 30;

    /// <summary>The most characters looked for, as in a search of the Sources: SQLite's work grows faster than the words do.</summary>
    public const int MaxText = AgentSourceTools.MaxQuery;

    /// <summary>The columns that say what a Concept is, rather than its text.</summary>
    private const string AboutColumns = "{Name OtherNames Summary}";

    /// <summary>
    /// Turns what someone typed into an FTS5 query. Every word is quoted, so that words such as C++, AND or NEAR are
    /// only words, and the last one also matches the start of a word, so that results come while typing. Only the first
    /// <see cref="MaxText"/> characters count.
    /// </summary>
    /// <returns>Null when there is nothing to look for.</returns>
    public static string? QueryOf(string? text)
    {
        string looked = text ?? "";
        var words = looked[..Math.Min(looked.Length, MaxText)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => $"\"{w.Replace("\"", "\"\"")}\"")
            .ToList();
        if (words.Count == 0)
        {
            return null;
        }

        words[^1] += "*";
        return string.Join(' ', words);
    }

    /// <summary>The best matches first. A match in a name counts most, then in another name, the summary, then the text.</summary>
    /// <param name="withPersonalText">
    /// Whether text marked personal may be looked through. Without it, a Concept with a Section marked personal is found only
    /// by its name, other names and summary, with no excerpt. The order is then by where the words are, and the latest
    /// explored first: bm25 counts how often a word is anywhere, personal text included.
    /// </param>
    public static async Task<List<SearchResult>> FindAsync(
        LapillosDb db, Guid personId, string? text, Subject? subject = null, JourneyAge? age = null, CancellationToken ct = default,
        bool withPersonalText = true)
    {
        if (QueryOf(text) is not { } query)
        {
            return [];
        }

        string name = $"Name : ({query})", about = $"{AboutColumns} : ({query})", personal = nameof(Visibility.Personal);
        string subjectName = subject?.ToString() ?? "";
        string privately = nameof(Sharing.Private);
        var (from, to) = JourneyLibrary.SpanOf(age, DateTime.UtcNow);
        var hits = await db.Database.SqlQuery<Hit>($"""
            SELECT ConceptSearch.rowid AS ConceptId,
                   CASE WHEN {withPersonalText} OR NOT EXISTS (
                       SELECT 1 FROM Sections WHERE Sections.ConceptId = Concepts.Id AND Sections.Visibility = {personal})
                   THEN snippet(ConceptSearch, 3, char(2), char(3), '…', 24) ELSE '' END AS Excerpt,
                   highlight(ConceptSearch, 1, char(2), char(3)) AS OtherNames
            FROM ConceptSearch
            JOIN Concepts ON Concepts.Id = ConceptSearch.rowid
            JOIN Journeys ON Journeys.Id = Concepts.JourneyId
            WHERE ConceptSearch MATCH {query} AND (Journeys.OwnerId = {personId} OR Journeys.Sharing <> {privately})
              AND ({subjectName} = '' OR Journeys.Subject = {subjectName})
              AND Journeys.UpdatedAt >= {from} AND Journeys.UpdatedAt < {to}
              AND ({withPersonalText} OR NOT EXISTS (
                       SELECT 1 FROM Sections WHERE Sections.ConceptId = Concepts.Id AND Sections.Visibility = {personal})
                   OR ConceptSearch.rowid IN (SELECT rowid FROM ConceptSearch WHERE ConceptSearch MATCH {about}))
            ORDER BY CASE WHEN {withPersonalText} THEN bm25(ConceptSearch, 10.0, 8.0, 5.0, 1.0)
                       WHEN ConceptSearch.rowid IN (SELECT rowid FROM ConceptSearch WHERE ConceptSearch MATCH {name}) THEN 0
                       WHEN ConceptSearch.rowid IN (SELECT rowid FROM ConceptSearch WHERE ConceptSearch MATCH {about}) THEN 1
                       ELSE 2 END,
                     Concepts.ExploredAt DESC
            LIMIT {Limit}
            """).ToListAsync(ct);
        if (hits.Count == 0)
        {
            return [];
        }

        // The routes need every Concept above each match. Those are all explored, so they are what gets loaded.
        var ids = hits.Select(h => h.ConceptId).ToList();
        var concepts = db.Set<Concept>().AsNoTracking();
        var journeyIds = await concepts.Where(c => ids.Contains(c.Id))
            .Select(c => EF.Property<Guid>(c, "JourneyId")).Distinct().ToListAsync(ct);
        var journeys = await db.Journeys.AsNoTracking().Where(j => journeyIds.Contains(j.Id))
            .ToDictionaryAsync(j => j.Id, j => new { j.OwnerId, Archived = j.ArchivedAt != null }, ct);
        var names = await JourneyAccessRules.NamesAsync(db, journeys.Values.Select(j => j.OwnerId), ct);
        var explored = await concepts
            .Where(c => journeyIds.Contains(EF.Property<Guid>(c, "JourneyId")) && c.ExploredAt != null)
            .Select(c => new
            {
                c.Id,
                c.Name,
                ExploredAt = c.ExploredAt!.Value,
                JourneyId = EF.Property<Guid>(c, "JourneyId"),
                ParentId = EF.Property<int?>(c, "ParentId"),
            })
            .ToDictionaryAsync(c => c.Id, ct);

        return [.. hits.Where(h => explored.ContainsKey(h.ConceptId)).Select(h =>
        {
            var concept = explored[h.ConceptId];
            var route = new List<string>();
            for (int? id = concept.ParentId; id is { } parent && explored.TryGetValue(parent, out var above); id = above.ParentId) { route.Insert(0, above.Name); }
            var (owner, archived) = (journeys[concept.JourneyId].OwnerId, journeys[concept.JourneyId].Archived);
            return new SearchResult(
                concept.JourneyId, route.FirstOrDefault() ?? concept.Name, View.Id(concept.Id), concept.Name, h.Excerpt,
                route, concept.ExploredAt, owner == personId ? Whose.Mine : Whose.Shared,
                new OwnerView(owner, names.GetValueOrDefault(owner, "")), archived && owner == personId, Matched(h.OtherNames));
        })];
    }

    /// <summary>The first of the other names with a matching word in it, without the marks around the words.</summary>
    private static string? Matched(string? otherNames) => (otherNames ?? "")
        .Split(LapillosDb.OtherNamesBetween)
        .FirstOrDefault(n => n.Contains(MatchStart))?
        .Replace(MatchStart.ToString(), "").Replace(MatchEnd.ToString(), "");

    private sealed record Hit(int ConceptId, string Excerpt, string? OtherNames);
}
