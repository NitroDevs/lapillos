using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Lapillos.Tests;

/// <summary>
/// What a journey dates (ADR 0037): agents give Concepts their Events and the journey its Eras, each quote is looked for in
/// what the Concept cites now, personal text stays personal, and a file carries it all.
/// </summary>
public sealed class TimelineTests : IAsyncDisposable
{
    private const string Battle = "The battle of Lexington was fought on April 19, 1775.";
    private const string Diary = "My grandfather marched home in the spring of 1776.";

    private readonly LogRecorder logs = new();
    private readonly List<RunningApp> apps = [];
    private readonly List<IAsyncDisposable> agents = [];
    private readonly List<HttpClient> https = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var agent in agents)
        {
            await agent.DisposeAsync();
        }

        foreach (var http in https)
        {
            http.Dispose();
        }

        foreach (var app in apps)
        {
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task An_agent_dates_Concepts_and_the_app_reads_them_in_order_with_where_each_quote_is_cited()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        string peace = await AddConceptAsync(mcp, id, root, "Peace of Paris");

        var answer = Json(await mcp.CallToolAsync("set_timeline", Args(new
        {
            journeyId = id,
            model = "claude-opus",
            concepts = new object[]
            {
                new { conceptId = peace, events = new[] { new { name = "Peace is signed", date = "1783-09-03", visibility = "public" } } },
                new { conceptId = root, events = new object[] { Lexington(), new { name = "Taxes bite", date = "176X~", visibility = "public" } } },
            },
            eras = new object[] { new { name = "The new nation", date = "1783/.." }, new { name = "The war", date = "1775/1783", conceptId = root } },
        })));

        Assert.Equal(["Taxes bite", "Lexington", "Peace is signed"], Names(answer));
        var read = await GetJsonAsync(app.Client, $"/api/journeys/{id}/timeline");
        Assert.Equal(["Taxes bite", "Lexington", "Peace is signed"], Names(read));
        var lexington = read.GetProperty("events")[1];
        Assert.Equal((root, "1775-04-19", "public"), (Str(lexington, "conceptId"), Str(lexington, "date"), Str(lexington, "visibility")));
        Assert.Equal("fought on April 19, 1775", Str(lexington, "quote"));
        Assert.Equal((1, "Lexington and Concord"), (lexington.GetProperty("citation").GetProperty("number").GetInt32(), Str(lexington.GetProperty("citation"), "title")));
        Assert.Equal(("Claude Code", "claude-opus"), (Str(lexington.GetProperty("agent"), "name"), Str(lexington, "model")));
        // One without a quote is the agent's claim.
        Assert.Equal(JsonValueKind.Null, read.GetProperty("events")[0].GetProperty("citation").ValueKind);
        Assert.Equal([("The war", root), ("The new nation", null)], read.GetProperty("eras").EnumerateArray().Select(e => (Str(e, "name")!, Str(e, "conceptId"))));
        Assert.Equal(Text(await mcp.CallToolAsync("get_timeline", Args(new { journeyId = id }))), read.GetRawText());

        // An open page asks again and hears nothing until something changes.
        var first = await app.Client.GetAsync($"/api/journeys/{id}/timeline");
        using var again = new HttpRequestMessage(HttpMethod.Get, $"/api/journeys/{id}/timeline");
        again.Headers.TryAddWithoutValidation("If-None-Match", first.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NotModified, (await app.Client.SendAsync(again)).StatusCode);
    }

    [Fact]
    public async Task Each_list_given_replaces_the_one_before_and_what_is_left_out_or_the_same_stays()
    {
        var (_, mcp, id, root) = await RevolutionAsync();
        string other = await AddConceptAsync(mcp, id, root, "Saratoga");
        var saratoga = new { name = "Saratoga", date = "1777-10-17", visibility = "public" };
        await SetAsync(mcp, id, [Of(root, Lexington(), new { name = "Bunker Hill", date = "1775-06-17", visibility = "public" }), Of(other, saratoga)],
            [new { name = "The war", date = "1775/1783" }]);
        var before = await TimelineAsync(mcp, id);
        async Task<DateTime> ChangedAsync() => Json(await mcp.CallToolAsync("get_journey", Args(new { journeyId = id }))).GetProperty("updatedAt").GetDateTime();
        var changed = await ChangedAsync();

        // The same again changes nothing at all.
        await SetAsync(mcp, id, [Of(other, saratoga)], [new { name = "The war", date = "1775/1783" }]);
        Assert.Equal(before.GetRawText(), (await TimelineAsync(mcp, id)).GetRawText());
        Assert.Equal(changed, await ChangedAsync());

        // One Event corrected, one gone, and the other Concept and the Eras as they were.
        await SetAsync(mcp, id, [Of(root, new { name = "Lexington", date = "1775-04-19", visibility = "public" })]);
        var after = await TimelineAsync(mcp, id);
        Assert.Equal(["Lexington", "Saratoga"], Names(after));
        Assert.Null(Str(after.GetProperty("events")[0], "quote"));
        Assert.Equal(before.GetProperty("events")[2].GetRawText(), after.GetProperty("events")[1].GetRawText());
        Assert.Equal(before.GetProperty("eras").GetRawText(), after.GetProperty("eras").GetRawText());
        Assert.True(await ChangedAsync() > changed);

        await SetAsync(mcp, id, [Of(root), Of(other)], []);
        after = await TimelineAsync(mcp, id);
        Assert.Equal((0, 0), (after.GetProperty("events").GetArrayLength(), after.GetProperty("eras").GetArrayLength()));
    }

    [Fact]
    public async Task Every_problem_is_heard_with_where_it_is_and_nothing_is_saved()
    {
        var (_, mcp, id, root) = await RevolutionAsync();
        string other = await AddConceptAsync(mcp, id, root, "Saratoga");

        var refused = await mcp.CallToolAsync("set_timeline", Args(new
        {
            journeyId = id,
            model = "claude-opus",
            concepts = new object?[]
            {
                Of(root,
                    Lexington(),
                    new { name = "Lexington", date = "1775-04-19", visibility = "public" },
                    new { name = "No such day", date = "1775-02-30", visibility = "public" },
                    new { name = "Hidden or not", date = "1775" },
                    new { name = "", date = "1775", visibility = "public" },
                    new { name = "Not said", date = "1775", visibility = "public", quote = "fought on April 20, 1775" },
                    new { name = "Too long", date = "1775", visibility = "public", quote = new string('a', 301) },
                    null!),
                Of("c999999", Lexington()),
                Of(root),
                Of(other, [.. Enumerable.Range(0, 21).Select(i => (object)new { name = $"Event {i}", date = "1777", visibility = "public" })]),
                null,
            },
            eras = new object?[]
            {
                new { name = "The war", date = "1775/1783" },
                new { name = "The later war", date = "1780/1783" },
                new { name = "The start", date = "1774", conceptId = "c999999" },
                new { name = "Whenever", date = "long ago" },
                null,
            },
        }));

        Assert.Equal((400, "journeyInvalid"), Refusal(refused));
        Assert.Equal(
            [
                "$.concepts[0].events[1]", "$.concepts[0].events[2].date", "$.concepts[0].events[3].visibility", "$.concepts[0].events[4].name",
                "$.concepts[0].events[5].quote", "$.concepts[0].events[6].quote", "$.concepts[0].events[7].visibility",
                "$.concepts[1].conceptId", "$.concepts[2].conceptId", "$.concepts[3].events", "$.concepts[4].conceptId",
                "$.eras[1].date", "$.eras[2].conceptId", "$.eras[3].date", "$.eras[4].name",
            ],
            Problems(refused).Select(p => p.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["$.eras"], Problems(await mcp.CallToolAsync("set_timeline", Args(new
        {
            journeyId = id,
            model = "claude-opus",
            eras = Enumerable.Range(0, 9).Select(i => new { name = $"Era {i}", date = $"17{i}X" }),
        }))).Select(p => p.Path));
        Assert.Equal(["$.model"], Problems(await mcp.CallToolAsync("set_timeline", Args(new { journeyId = id, model = " " }))).Select(p => p.Path));
        Assert.Equal((404, "notFound"), Refusal(await mcp.CallToolAsync("set_timeline", Args(new { journeyId = Guid.NewGuid(), model = "m" }))));
        var timeline = await TimelineAsync(mcp, id);
        Assert.Equal((0, 0), (timeline.GetProperty("events").GetArrayLength(), timeline.GetProperty("eras").GetArrayLength()));
    }

    [Fact]
    public async Task What_is_personal_is_kept_from_a_public_link_and_a_plain_token_which_cannot_take_it_away()
    {
        var (app, full, id, root) = await RevolutionAsync();
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        object march = new { name = "The march home", date = "1776~", visibility = "public", quote = "marched home in the spring of 1776" };
        object secret = new { name = "A family secret", date = "1777", visibility = "personal" };

        // A quote it may not read is answered as one that isn't there.
        Assert.Equal(["$.concepts[0].events[0].quote"], Problems(await plain.CallToolAsync("set_timeline", Args(new { journeyId = id, model = "m", concepts = new[] { Of(root, march) } }))).Select(p => p.Path));

        await SetAsync(full, id, [Of(root, Lexington(), march, secret)], [new { name = "The war", date = "1775/1783", conceptId = root }]);
        Assert.Equal(["Lexington", "The march home", "A family secret"], Names(await TimelineAsync(full, id)));
        Assert.Equal(["Lexington"], Names(await TimelineAsync(plain, id)));
        string link = await PublicAsync(app, id);
        var open = await GetJsonAsync(app.Client, link);
        Assert.Equal(["Lexington"], Names(open));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null),
            (open.GetProperty("events")[0].GetProperty("agent").GetProperty("readerId").ValueKind, open.GetProperty("eras")[0].GetProperty("agent").GetProperty("reader").ValueKind));

        // The plain token gives the whole list it knows of, and the rest stays.
        await SetAsync(plain, id, [Of(root, new { name = "Concord", date = "1775-04-19", visibility = "public" })]);
        Assert.Equal(["Concord", "The march home", "A family secret"], Names(await TimelineAsync(full, id)));
        // Guessing one that is hidden is answered as any other, and the hidden one stays.
        object guess = new { name = "A family secret", date = "1777", visibility = "public" };
        await SetAsync(plain, id, [Of(root, guess)]);
        Assert.Equal(["The march home", "A family secret", "A family secret"], Names(await TimelineAsync(full, id)));
        await SetAsync(plain, id, [Of(root, new { name = "Concord", date = "1775-04-19", visibility = "public" })]);
        // Nor does it give what it could never see again.
        Assert.Equal(["$.concepts[0].events[0].visibility"], Problems(await plain.CallToolAsync("set_timeline", Args(new { journeyId = id, model = "m", concepts = new[] { Of(root, secret) } }))).Select(p => p.Path));

        // Once nothing cites the words, they may have been personal, so writing the text again doesn't publish their Event.
        await WithDbAsync(app, db => db.Set<Passage>().ExecuteUpdateAsync(set => set.SetProperty(p => p.Text, "Nothing of the kind.")));
        open = await GetJsonAsync(app.Client, link);
        Assert.Equal(["Concord"], Names(open));
        Assert.Equal(["Concord"], Names(await TimelineAsync(plain, id)));
        Assert.DoesNotContain("The march home", await app.Client.GetStringAsync($"/api/journeys/{id}/export?personalText=false"), StringComparison.Ordinal);
        var kept = (await TimelineAsync(full, id)).GetProperty("events")[1];
        Assert.Equal(("marched home in the spring of 1776", JsonValueKind.Null), (Str(kept, "quote"), kept.GetProperty("citation").ValueKind));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync($"/api/public/{new string('x', 22)}/timeline")).StatusCode);

        // Dated again, it takes the place of the one left behind.
        await SetAsync(plain, id, [Of(root, new { name = "The march home", date = "1776~", visibility = "public" })]);
        Assert.Equal(["The march home", "A family secret"], Names(await TimelineAsync(full, id)));
        Assert.Equal(["The march home"], Names(await GetJsonAsync(app.Client, link)));
    }

    [Fact]
    public async Task A_quote_no_longer_cited_is_only_for_the_owners_agent_and_whom_it_was_given_for()
    {
        var (app, owner, id, root) = await RevolutionAsync();
        await ShareAsync(app.Client, id, "edit");
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var hers = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        await SetAsync(owner, id, [Of(root, Lexington())]);
        await SetAsync(hers, id, [Of(root, new { name = "First shots", date = "1775-04-19", visibility = "public", quote = "battle of Lexington was fought" })]);

        await WithDbAsync(app, db => db.Set<Passage>().ExecuteUpdateAsync(set => set.SetProperty(p => p.Text, "Nothing of the kind.")));

        Assert.Equal(["Lexington", "First shots"], Names(await TimelineAsync(owner, id)));
        Assert.Equal(["First shots"], Names(await TimelineAsync(hers, id)));
        // In the app whoever reads a journey reads all of it.
        Assert.Equal(["Lexington", "First shots"], Names(await GetJsonAsync(bea, $"/api/journeys/{id}/timeline")));
    }

    [Fact]
    public async Task A_Concept_given_without_its_Events_keeps_them_and_one_that_has_more_than_are_given_at_once_can_be_corrected()
    {
        var (_, mcp, id, root) = await RevolutionAsync();
        await SetAsync(mcp, id, [Of(root, Lexington())]);
        foreach (object wrong in new object[] { new { conceptId = root, event_ = 1 }, new { conceptId = root, events = (object?)null } })
        {
            Assert.Equal(["$.concepts[0].events"], Problems(await mcp.CallToolAsync("set_timeline", Args(new { journeyId = id, model = "m", concepts = new[] { wrong } }))).Select(p => p.Path));
        }

        Assert.Equal(["Lexington"], Names(await TimelineAsync(mcp, id)));

        // As a file made by hand may be: 25 Events, with no agent named.
        var file = JsonNode.Parse(Text(await mcp.CallToolAsync("export_journey", Args(new { journeyId = id }))))!;
        file["concepts"]![0]!["events"] = new JsonArray([.. Enumerable.Range(0, 25).Select(i => (JsonNode)new JsonObject
        {
            ["name"] = $"Event {i:00}",
            ["date"] = "1777",
            ["visibility"] = "public",
            ["writtenAt"] = "2026-12-29T00:00:00Z",
        })]);
        var copy = Json(await mcp.CallToolAsync("import_journey", Args(new { journey = file })));
        string copyId = Str(copy, "id")!, start = Str(copy, "rootId")!;
        static object[] Given(int count) => [.. Enumerable.Range(0, count).Select(i => (object)new { name = $"Event {i:00}", date = i == 0 ? "1776" : "1777", visibility = "public" })];
        await SetAsync(mcp, copyId, [Of(start, Given(25))]);
        Assert.Equal("1776", Str((await TimelineAsync(mcp, copyId)).GetProperty("events")[0], "date"));
        Assert.Equal(["$.concepts[0].events"], Problems(await mcp.CallToolAsync("set_timeline", Args(new { journeyId = copyId, model = "m", concepts = new[] { Of(start, Given(26)) } }))).Select(p => p.Path));
        await SetAsync(mcp, copyId, [Of(start)]);
        Assert.Empty(Names(await TimelineAsync(mcp, copyId)));
    }

    [Fact]
    public async Task Many_quotes_in_long_Passages_and_odd_characters_still_answer_at_once()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        await SetAsync(mcp, id, [Of(root, Lexington())]);
        string link = await PublicAsync(app, id);
        await WithDbAsync(app, async db =>
        {
            var journey = await db.Journeys.Include(j => j.Concepts).ThenInclude(c => c.Events)
                .Include(j => j.Concepts).ThenInclude(c => c.Sections).ThenInclude(s => s.Passages).AsSplitQuery().SingleAsync();
            var concept = journey.Concepts[0];
            concept.Events.AddRange(Enumerable.Range(0, 499).Select(i => new DatedEvent($"Event {i}", "1777", DateTime.UtcNow) { Quote = $"never said in any Passage {i}" }));
            await db.SaveChangesAsync();
            string words = string.Concat(Enumerable.Repeat("Some words of a long Passage. ", 660));
            await db.Set<Passage>().ExecuteUpdateAsync(set => set.SetProperty(p => p.Text, p => words + "\ufffe" + p.Text));
        });

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(["Lexington"], Names(await GetJsonAsync(app.Client, link)));
        Assert.Equal(500, Names(await GetJsonAsync(app.Client, $"/api/journeys/{id}/timeline")).Count());
        // Far more than it takes, and far less than making each Passage ready again for each quote did.
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Contains("fought on April 19, 1775", await app.Client.GetStringAsync($"/api/journeys/{id}/export"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_shared_journey_an_agent_changes_only_its_own_Persons_Events_and_Eras()
    {
        var (app, owner, id, root) = await RevolutionAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        var hers = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        object set = new { journeyId = id, model = "m", concepts = new[] { Of(root, new { name = "Concord", date = "1775-04-19", visibility = "public" }) } };
        await SetAsync(owner, id, [Of(root, Lexington())], [new { name = "The war", date = "1775/1783" }]);

        Assert.Equal((404, "notFound"), Refusal(await hers.CallToolAsync("set_timeline", Args(set))));
        Assert.Equal(HttpStatusCode.NotFound, (await bea.GetAsync($"/api/journeys/{id}/timeline")).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal(["Lexington"], Names(await GetJsonAsync(bea, $"/api/journeys/{id}/timeline")));
        Assert.Equal(403, Refusal(await hers.CallToolAsync("set_timeline", Args(set))).Status);
        await ShareAsync(app.Client, id, "edit");
        Json(await hers.CallToolAsync("set_timeline", Args(set)));

        Assert.Equal(["Lexington", "Concord"], Names(await TimelineAsync(owner, id)));
        Assert.Equal((403, "ownerOnly"), Refusal(await hers.CallToolAsync("set_timeline", Args(new { journeyId = id, model = "m", eras = new[] { new { name = "Hers", date = "17XX" } } }))));
        // Giving the Eras as they are asks for nothing.
        await SetAsync(hers, id, [], [new { name = "The war", date = "1775/1783" }]);
        // Nor may she make the owner's personal text public.
        Assert.Equal((403, "ownerOnly"), Refusal(await hers.CallToolAsync("set_timeline", Args(new
        {
            journeyId = id,
            model = "m",
            concepts = new[] { Of(root, new { name = "The march home", date = "1776", visibility = "public", quote = "marched home in the spring of 1776" }) },
        }))));

        await SetAsync(owner, id, [Of(root)], []);
        Assert.Equal(["Concord"], Names(await TimelineAsync(owner, id)));
    }

    [Fact]
    public async Task A_file_carries_Events_and_Eras_and_an_import_keeps_them_for_its_importer_to_correct()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        await SetAsync(mcp, id, [Of(root, Lexington(), new { name = "A family secret", date = "1777", visibility = "personal", quote = "marched home in the spring of 1776" })],
            [new { name = "The war", date = "1775/1783", conceptId = root }]);

        string file = await app.Client.GetStringAsync($"/api/journeys/{id}/export");
        var made = await app.Client.PostAsync("/api/journeys/import", new StringContent(file, System.Text.Encoding.UTF8, "application/json"));
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());
        var journey = await made.Content.ReadFromJsonAsync<JsonElement>();
        string copy = Str(journey, "id")!, start = Str(journey, "rootId")!;

        // The same from one to the other, but for ids and whom the agent wrote for.
        static string Dates(string export) => string.Concat(new[] { JsonNode.Parse(export)!["concepts"]![0]!["events"]!, JsonNode.Parse(export)!["eras"]! }
            .Select(n => System.Text.RegularExpressions.Regex.Replace(n.ToJsonString(), "\"(readerId|conceptId)\":[^,}]*", "")));
        Assert.Equal(Dates(file), Dates(await app.Client.GetStringAsync($"/api/journeys/{copy}/export")));
        Assert.Equal(start, Str((await TimelineAsync(mcp, copy)).GetProperty("eras")[0], "conceptId"));
        await SetAsync(mcp, copy, [Of(start, new { name = "Concord", date = "1775-04-19", visibility = "public" })]);
        Assert.Equal(["Concord"], Names(await TimelineAsync(mcp, copy)));

        string repository = await app.Client.GetStringAsync($"/api/journeys/{id}/export?for=repository");
        Assert.DoesNotContain("A family secret", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("\"reader\": \"Ada\"", repository, StringComparison.Ordinal);
        Assert.Contains("\"date\": \"1775-04-19\"", repository, StringComparison.Ordinal);

        // A file from before has neither, and one that breaks a rule says where.
        var old = JsonNode.Parse(file)!;
        old["version"] = 41;
        old["concepts"]![0]!.AsObject().Remove("events");
        old.AsObject().Remove("eras");
        var (before, _) = JourneyImport.Build(JourneyImport.Read(System.Text.Encoding.UTF8.GetBytes(old.ToJsonString())), Guid.NewGuid(), DateTime.UtcNow, []);
        Assert.Equal((0, 0), (before.Root.Events.Count, before.Eras.Count));
        var wrong = JsonNode.Parse(file)!;
        wrong["concepts"]![0]!["events"]![1]!["date"] = "1777-02-30";
        Assert.Equal("$.concepts[0].events[1].date", Assert.Throws<ImportException>(() => Build(wrong)).Path);
        // A vague one sorted between two that overlap doesn't hide it.
        wrong = JsonNode.Parse(file)!;
        wrong["eras"] = new JsonArray([.. new[] { "1720/1730", "1700/1750", "17XX/1710" }.Select(date =>
            (JsonNode)new JsonObject { ["name"] = date, ["date"] = date, ["writtenAt"] = "2026-12-29T00:00:00Z" })]);
        Assert.Contains("$.eras[0].date", Assert.Throws<ImportException>(() => Build(wrong)).Problems.Select(p => p.Path));
        wrong = JsonNode.Parse(file)!;
        wrong["eras"]!.AsArray().Add(new JsonObject { ["name"] = "Another", ["date"] = "1780/..", ["writtenAt"] = "2026-12-29T00:00:00Z" });
        Assert.Equal("$.eras[1].date", Assert.Throws<ImportException>(() => Build(wrong)).Path);

        static void Build(JsonNode node) =>
            JourneyImport.Build(JourneyImport.Read(System.Text.Encoding.UTF8.GetBytes(node.ToJsonString())), Guid.NewGuid(), DateTime.UtcNow, []);
    }

    [Fact]
    public async Task Merging_moves_Events_once_and_deleting_a_Concept_takes_its_own_and_leaves_its_Era()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        string kept = await AddConceptAsync(mcp, id, root, "Saratoga"), merged = await AddConceptAsync(mcp, id, root, "Battle of Saratoga");
        foreach (string concept in new[] { kept, merged })
        {
            Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = concept, section = new { text = "A battle.", model = "m", visibility = "public" } })));
        }

        object won = new { name = "Saratoga is won", date = "1777-10-17", visibility = "public" };
        await SetAsync(mcp, id, [Of(kept, won), Of(merged, won, new { name = "Freeman's Farm", date = "1777-09-19", visibility = "public" })],
            [new { name = "The turning point", date = "1777", conceptId = merged }]);

        var done = await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{kept}/merge", new { conceptId = merged });
        Assert.True(done.IsSuccessStatusCode, await done.Content.ReadAsStringAsync());

        var timeline = await TimelineAsync(mcp, id);
        Assert.Equal(["Freeman's Farm", "Saratoga is won"], Names(timeline));
        Assert.All(timeline.GetProperty("events").EnumerateArray(), e => Assert.Equal(kept, Str(e, "conceptId")));
        Assert.Equal(kept, Str(timeline.GetProperty("eras")[0], "conceptId"));

        Assert.Equal(HttpStatusCode.OK, (await app.Client.DeleteAsync($"/api/journeys/{id}/concepts/{kept}")).StatusCode);
        timeline = await TimelineAsync(mcp, id);
        Assert.Empty(Names(timeline));
        Assert.Equal(("The turning point", null), (Str(timeline.GetProperty("eras")[0], "name"), Str(timeline.GetProperty("eras")[0], "conceptId")));
    }

    [Fact]
    public async Task A_Person_corrects_an_Event_by_hand_and_agents_leave_it_so()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        await SetAsync(mcp, id, [Of(root, new { name = "Lexington", date = "1775-04-18", visibility = "public", quote = "fought on April 19, 1775" }, new { name = "Taxes bite", date = "176X", visibility = "public" })]);
        var wrong = (await TimelineAsync(mcp, id)).GetProperty("events")[1];
        string address = $"/api/journeys/{id}/timeline/events/{wrong.GetProperty("id").GetInt32()}";

        // Saved as it was, it is still the agent's.
        Assert.Equal((204, null), await PutAsync(app.Client, address, new { name = "Lexington", date = "1775-04-18", visibility = "public", quote = "fought on April 19, 1775" }));
        Assert.Equal(JsonValueKind.Null, (await TimelineAsync(mcp, id)).GetProperty("events")[1].GetProperty("correctedBy").ValueKind);

        Assert.Equal((204, null), await PutAsync(app.Client, address, new { name = " Battle of  Lexington ", date = "1775-04-19", visibility = "public", quote = "fought on April 19, 1775" }));
        var right = (await GetJsonAsync(app.Client, $"/api/journeys/{id}/timeline")).GetProperty("events")[1];
        Assert.Equal(("Battle of Lexington", "1775-04-19", "fought on April 19, 1775"), (Str(right, "name"), Str(right, "date"), Str(right, "quote")));
        Assert.Equal(wrong.GetProperty("id").GetInt32(), right.GetProperty("id").GetInt32());
        Assert.Equal("Ada", Str(right.GetProperty("correctedBy"), "name"));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (right.GetProperty("agent").ValueKind, right.GetProperty("model").ValueKind));
        Assert.Equal(JsonValueKind.Object, right.GetProperty("citation").ValueKind);

        // The agent's list leaves it alone, given as it is now or not at all, and can't bring the wrong date back.
        await SetAsync(mcp, id, [Of(root, new { name = "Taxes bite", date = "176X~", visibility = "public" })]);
        Assert.Equal(["Taxes bite", "Battle of Lexington"], Names(await TimelineAsync(mcp, id)));
        await SetAsync(mcp, id, [Of(root, new { name = "Battle of Lexington", date = "1775-04-19", visibility = "public" })]);
        Assert.Equal(["Battle of Lexington"], Names(await TimelineAsync(mcp, id)));
        Assert.Equal("Ada", Str((await TimelineAsync(mcp, id)).GetProperty("events")[0].GetProperty("correctedBy"), "name"));
        var (path, message) = Assert.Single(Problems(await mcp.CallToolAsync("set_timeline", Args(new
        {
            journeyId = id,
            model = "m",
            concepts = new[] { Of(root, new { name = "battle of lexington", date = "1775-04-18", visibility = "public" }) },
        }))));
        Assert.Equal("$.concepts[0].events[0]", path);
        Assert.Contains("corrected \"Battle of Lexington\" by hand, to 1775-04-19", message, StringComparison.Ordinal);

        // A public link doesn't say who.
        var open = (await GetJsonAsync(app.Client, await PublicAsync(app, id))).GetProperty("events")[0];
        Assert.Equal(JsonValueKind.Null, open.GetProperty("correctedBy").ValueKind);

        Assert.Equal(HttpStatusCode.NoContent, (await app.Client.DeleteAsync(address)).StatusCode);
        Assert.Empty(Names(await TimelineAsync(mcp, id)));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.DeleteAsync(address)).StatusCode);
        Assert.Equal((404, "eventGone"), await PutAsync(app.Client, address, new { name = "Lexington", date = "1775", visibility = "public" }));
    }

    [Fact]
    public async Task A_correction_that_cant_be_taken_says_why_and_changes_nothing()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        await SetAsync(mcp, id, [Of(root, Lexington(), new { name = "Concord", date = "1775-04-19", visibility = "public" })]);
        var before = await TimelineAsync(mcp, id);
        string address = $"/api/journeys/{id}/timeline/events/{before.GetProperty("events")[0].GetProperty("id").GetInt32()}";

        foreach (object bad in new object[]
        {
            new { name = "", date = "1775", visibility = "public" },
            new { name = new string('x', 61), date = "1775", visibility = "public" },
            new { name = "Lexington", date = "1775-02-30", visibility = "public" },
            new { name = "Lexington", date = "19 April 1775", visibility = "public" },
            new { name = "Lexington", date = "1775" },
            new { name = "Lexington", date = "1775", visibility = "public", quote = "words that no Passage has" },
        })
        {
            Assert.Equal((400, "eventInvalid"), await PutAsync(app.Client, address, bad));
        }

        Assert.Equal((409, "eventTwice"), await PutAsync(app.Client, address, new { name = "concord", date = "1775-04-19", visibility = "public" }));
        Assert.Equal(before.GetRawText(), (await TimelineAsync(mcp, id)).GetRawText());

        // Another journey's Event isn't found through this one.
        string other = Str(Json(await mcp.CallToolAsync("start_journey", Args(new { name = "French Revolution" }))), "id")!;
        Assert.Equal((404, "eventGone"), await PutAsync(app.Client, address.Replace(id, other, StringComparison.Ordinal), new { name = "Lexington", date = "1775", visibility = "public" }));
    }

    [Fact]
    public async Task Who_may_edit_a_shared_journey_changes_by_hand_only_the_Events_given_for_them()
    {
        var (app, owner, id, root) = await RevolutionAsync();
        var bea = await AddPersonAsync(app, "Bea", "bea@example.com");
        await SetAsync(owner, id, [Of(root, Lexington())]);
        string his = Address(await TimelineAsync(owner, id), id, "Lexington");
        object change = new { name = "Lexington", date = "1775", visibility = "public" };
        Assert.Equal(HttpStatusCode.NotFound, (await bea.PutAsJsonAsync(his, change)).StatusCode);
        await ShareAsync(app.Client, id, "read");
        Assert.Equal((403, "readOnly"), await PutAsync(bea, his, change));
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.DeleteAsync(his)).StatusCode);
        await ShareAsync(app.Client, id, "edit");
        Assert.Equal((403, "ownerOnly"), await PutAsync(bea, his, change));
        Assert.Equal(HttpStatusCode.Forbidden, (await bea.DeleteAsync(his)).StatusCode);

        // Hers she corrects, but what a public link leaves out is the owner's to show: here as its quote is personal text.
        var hers = await ConnectAsync(app, await TokenAsync(bea, "write", includesPersonal: true));
        await SetAsync(hers, id, [Of(root, new { name = "The march home", date = "1776", visibility = "personal", quote = "marched home in the spring of 1776" })]);
        string march = Address(await TimelineAsync(hers, id), id, "The march home");
        Assert.Equal((204, null), await PutAsync(bea, march, new { name = "The march home", date = "1776-04~", visibility = "personal", quote = "marched home in the spring of 1776" }));
        Assert.Equal((403, "ownerOnly"), await PutAsync(bea, march, new { name = "The march home", date = "1776-04~", visibility = "public" }));
        Assert.Equal("Bea", Str((await TimelineAsync(owner, id)).GetProperty("events")[1].GetProperty("correctedBy"), "name"));
        // The owner's agent can't undo it, and the owner can.
        await SetAsync(owner, id, [Of(root)]);
        Assert.Equal(["The march home"], Names(await TimelineAsync(owner, id)));
        Assert.Equal((204, null), await PutAsync(app.Client, march, new { name = "The march home", date = "1776-04~", visibility = "public" }));
        Assert.Equal(["The march home"], Names(await GetJsonAsync(app.Client, await PublicAsync(app, id))));

        // A lock holds for the owner too.
        (await bea.PutAsync($"/api/journeys/{id}/lock", null)).EnsureSuccessStatusCode();
        Assert.Equal((423, "locked"), await PutAsync(app.Client, march, change));
        Assert.Equal(HttpStatusCode.Locked, (await app.Client.DeleteAsync(march)).StatusCode);
    }

    private static string Address(JsonElement timeline, string id, string name) => $"/api/journeys/{id}/timeline/events/" +
        timeline.GetProperty("events").EnumerateArray().Single(e => Str(e, "name") == name).GetProperty("id").GetInt32();

    [Fact]
    public async Task A_correction_an_agents_token_cant_see_stays_and_its_Event_isnt_given_again()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        var plain = await ConnectAsync(app, await TokenAsync(app.Client, "write"));
        object secret = new { name = "A secret", date = "1777", visibility = "public" };
        await SetAsync(plain, id, [Of(root, Lexington(), secret)]);

        // Made personal by hand, the same list again doesn't put it back on the public link, also where its date was corrected.
        foreach (string date in new[] { "1777", "1778" })
        {
            Assert.Equal((204, null), await PutAsync(app.Client, Address(await TimelineAsync(mcp, id), id, "A secret"), new { name = "A secret", date, visibility = "personal" }));
            await SetAsync(plain, id, [Of(root, Lexington(), secret)]);
            Assert.Equal(["Lexington", "A secret"], Names(await TimelineAsync(mcp, id)));
            Assert.Equal(["Lexington"], Names(await GetJsonAsync(app.Client, await PublicAsync(app, id))));
        }

        // With a quote that nothing cites any more, a plain token can't see it either.
        string lexington = Address(await TimelineAsync(mcp, id), id, "Lexington");
        Assert.Equal((204, null), await PutAsync(app.Client, lexington, new { name = "Lexington", date = "1775-04", visibility = "public", quote = "fought on April 19, 1775" }));
        await WithDbAsync(app, db => db.Set<Passage>().Where(p => p.Number == 1).ExecuteUpdateAsync(set => set.SetProperty(p => p.Text, "Nothing of the kind.")));
        await SetAsync(plain, id, [Of(root, new { name = "Lexington", date = "1775-04", visibility = "public" })]);
        var kept = (await TimelineAsync(mcp, id)).GetProperty("events")[0];
        Assert.Equal(("Lexington", "Ada", "fought on April 19, 1775"), (Str(kept, "name"), Str(kept.GetProperty("correctedBy"), "name"), Str(kept, "quote")));
        Assert.Equal(2, Names(await TimelineAsync(mcp, id)).Count());
        // The quote it has is left as it is, though it couldn't be given now.
        Assert.Equal((204, null), await PutAsync(app.Client, lexington, new { name = "Lexington", date = "1775", visibility = "public", quote = "fought on April 19, 1775" }));
    }

    [Fact]
    public async Task Correcting_one_of_two_Events_of_a_name_leaves_the_other_to_its_agent()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        object first = new { name = "Elected", date = "1860-11-05", visibility = "public" }, second = new { name = "Elected", date = "1864-11-08", visibility = "public" };
        await SetAsync(mcp, id, [Of(root, first, second)]);
        var before = (await TimelineAsync(mcp, id)).GetProperty("events")[0];
        string address = $"/api/journeys/{id}/timeline/events/{before.GetProperty("id").GetInt32()}";
        string seen = Str(before, "writtenAt")!;
        Assert.Equal((204, null), await PutAsync(app.Client, address, new { name = "Elected", date = "1860-11-06", visibility = "public", writtenAt = seen }));

        await SetAsync(mcp, id, [Of(root, second)]);
        Assert.Equal(["1860-11-06", "1864-11-08"], (await TimelineAsync(mcp, id)).GetProperty("events").EnumerateArray().Select(e => Str(e, "date")));

        // Whoever still has it open as it was doesn't undo the correction.
        Assert.Equal((409, "eventChanged"), await PutAsync(app.Client, address, new { name = "Is elected", date = "1860-11-05", visibility = "public", writtenAt = seen }));
    }

    [Fact]
    public async Task Merging_keeps_the_Event_a_Person_corrected()
    {
        var (app, mcp, id, root) = await RevolutionAsync();
        string kept = await AddConceptAsync(mcp, id, root, "Saratoga"), merged = await AddConceptAsync(mcp, id, root, "Battle of Saratoga");
        foreach (string concept in new[] { kept, merged })
        {
            Json(await mcp.CallToolAsync("add_section", Args(new { journeyId = id, conceptId = concept, section = new { text = "A battle.", model = "m", visibility = "public" } })));
        }

        await SetAsync(mcp, id, [Of(merged, new { name = "Won", date = "1777-10-17", visibility = "public" })]);
        Assert.Equal((204, null), await PutAsync(app.Client, Address(await TimelineAsync(mcp, id), id, "Won"), new { name = "Won", date = "1777-10-17", visibility = "personal" }));
        await SetAsync(mcp, id, [Of(kept, new { name = "Won", date = "1777-10-17", visibility = "public" })]);

        (await app.Client.PostAsJsonAsync($"/api/journeys/{id}/concepts/{kept}/merge", new { conceptId = merged })).EnsureSuccessStatusCode();
        var won = Assert.Single((await TimelineAsync(mcp, id)).GetProperty("events").EnumerateArray());
        Assert.Equal((kept, "personal", "Ada"), (Str(won, "conceptId"), Str(won, "visibility"), Str(won.GetProperty("correctedBy"), "name")));
    }

    // Setting up.

    /// <summary>How a correction was answered, with its code when refused.</summary>
    private static async Task<(int Status, string? Code)> PutAsync(HttpClient client, string address, object change)
    {
        var answer = await client.PutAsJsonAsync(address, change);
        return ((int)answer.StatusCode, answer.IsSuccessStatusCode ? null : Str(await answer.Content.ReadFromJsonAsync<JsonElement>(), "code"));
    }

    private static object Lexington() => new { name = "Lexington", date = "1775-04-19", visibility = "public", quote = "fought on\n April 19, 1775" };

    private static object Of(string conceptId, params object[] events) => new { conceptId, events };

    /// <summary>A journey of one Concept, which cites a public Passage and a personal one, and a token of its owner's with personal text.</summary>
    private async Task<(RunningApp App, McpClient Mcp, string Id, string Root)> RevolutionAsync()
    {
        var app = await RunningApp.StartAsync(
            s => s.AddSingleton<ILoggerProvider>(logs),
            "--SignIn:Mode", "Links", "--SignIn:PublicUrl", "http://127.0.0.1", "--Mcp:Enabled", "true", "--Mcp:Write", "true");
        apps.Add(app);
        string setup = logs.Newest("SetupLink")!.Split('#')[1];
        (await app.Client.PostAsJsonAsync("/api/invites/accept", new { token = setup, name = "Ada", email = "ada@example.com" })).EnsureSuccessStatusCode();
        var mcp = await ConnectAsync(app, await TokenAsync(app.Client, "write", includesPersonal: true));
        var journey = Json(await mcp.CallToolAsync("start_journey", Args(new { name = "American Revolution" })));
        string id = Str(journey, "id")!, root = Str(journey, "rootId")!;
        Json(await mcp.CallToolAsync("add_section", Args(new
        {
            journeyId = id,
            conceptId = root,
            section = new
            {
                text = "It began at Lexington.[1] Some went home early.[2]",
                model = "claude-opus",
                visibility = "public",
                passages = new[]
                {
                    new { number = 1, source = "wikipedia", title = "Lexington and Concord", text = Battle, visibility = "public" },
                    new { number = 2, source = "wikipedia", title = "A diary", text = Diary, visibility = "personal" },
                },
            },
        })));
        return (app, mcp, id, root);
    }

    private static async Task<string> AddConceptAsync(McpClient mcp, string id, string parentId, string name) =>
        Str(Json(await mcp.CallToolAsync("add_concept", Args(new { journeyId = id, parentId, name, why = "It matters" }))), "conceptId")!;

    private static async Task SetAsync(McpClient mcp, string id, object[] concepts, object[]? eras = null) =>
        Json(await mcp.CallToolAsync("set_timeline", Args(eras is null
            ? new { journeyId = id, model = "claude-opus", concepts }
            : new { journeyId = id, model = "claude-opus", concepts, eras })));

    private static async Task<JsonElement> TimelineAsync(McpClient mcp, string id) =>
        Json(await mcp.CallToolAsync("get_timeline", Args(new { journeyId = id })));

    private static async Task<string> PublicAsync(RunningApp app, string id)
    {
        var on = await app.Client.PutAsync($"/api/journeys/{id}/public", null);
        string link = Str(await on.Content.ReadFromJsonAsync<JsonElement>(), "link")!;
        return $"/api/public/{link[(link.LastIndexOf('/') + 1)..]}/timeline";
    }

    private static async Task WithDbAsync(RunningApp app, Func<LapillosDb, Task> act)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await act(scope.ServiceProvider.GetRequiredService<LapillosDb>());
    }

    private async Task<HttpClient> AddPersonAsync(RunningApp app, string name, string email)
    {
        var made = await (await app.Client.PostAsJsonAsync("/api/admin/invites", new { role = "reader" })).Content.ReadFromJsonAsync<JsonElement>();
        var client = new HttpClient { BaseAddress = app.Client.BaseAddress };
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        https.Add(client);
        (await client.PostAsJsonAsync("/api/invites/accept", new { token = Str(made, "link")!.Split('#')[1], name, email })).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task ShareAsync(HttpClient client, string id, string sharing) =>
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync($"/api/journeys/{id}/sharing", new { sharing })).StatusCode);

    private static async Task<string> TokenAsync(HttpClient client, string access, bool includesPersonal = false)
    {
        var made = await client.PostAsJsonAsync("/api/me/agent-tokens", new { name = "Claude Code", access, includesPersonal });
        return Str(await made.Content.ReadFromJsonAsync<JsonElement>(), "token")!;
    }

    private async Task<McpClient> ConnectAsync(RunningApp app, string token)
    {
        var http = new HttpClient();
        https.Add(http);
        var client = await McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = new Uri(app.Client.BaseAddress!, "/mcp"),
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
                },
                http, NullLoggerFactory.Instance),
            loggerFactory: NullLoggerFactory.Instance);
        agents.Add(client);
        return client;
    }

    private static Dictionary<string, object?> Args(object value) =>
        JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(value, JsonSerializerOptions.Web))!;

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static JsonElement Json(CallToolResult result)
    {
        Assert.False(result.IsError == true, Text(result));
        return JsonSerializer.Deserialize<JsonElement>(Text(result));
    }

    private static (int Status, string? Code) Refusal(CallToolResult result)
    {
        Assert.True(result.IsError == true, Text(result));
        var refusal = JsonSerializer.Deserialize<JsonElement>(Text(result));
        return (refusal.GetProperty("status").GetInt32(), Str(refusal, "code"));
    }

    private static IEnumerable<(string? Path, string? Message)> Problems(CallToolResult result)
    {
        Assert.Equal(400, Refusal(result).Status);
        return JsonSerializer.Deserialize<JsonElement>(Text(result)).GetProperty("problems").EnumerateArray().Select(p => (Str(p, "path"), Str(p, "message")));
    }

    private static string? Str(JsonElement of, string name) => of.GetProperty(name).GetString();

    private static IEnumerable<string?> Names(JsonElement timeline) => timeline.GetProperty("events").EnumerateArray().Select(e => Str(e, "name"));

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string address) => await client.GetFromJsonAsync<JsonElement>(address);
}
