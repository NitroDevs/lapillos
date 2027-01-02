using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lapillos;

/// <summary>
/// Writes the same plain text for any Concept, with no AI provider and no cost, so that the app can be tried and
/// tested end to end. Chosen with the setting <c>LanguageModel</c> set to <c>Scripted</c>. Given Wikipedia's passages,
/// it cites the first.
/// </summary>
/// <remarks>
/// A Concept whose name says "out of quota" fails as a provider out of quota would, and its key check and Retry
/// pass, so that the reader's choice of another model can be tried without a key. With <c>Scripted:Spare</c> set to
/// true, a second scripted provider can be switched to, and it writes such a Concept, so that switching and trying
/// again can be seen to work.
/// </remarks>
/// <param name="provider">The provider's name, as the reader is shown it.</param>
public partial class ScriptedLanguageModel(string provider = LanguageModels.Scripted) : IProviderModel
{
    /// <summary>Offered as Related Topics, in this order, leaving out any already on the map or offered.</summary>
    public static readonly string[] Topics =
    [
        "Obsidian", "Pumice", "Tephra", "Scoria", "Caldera", "Fumarole", "Basalt", "Rhyolite",
        "Andesite", "Lahar", "Geyser", "Tuff", "Lava tube", "Pillow lava", "Volcanic bomb", "Ignimbrite",
    ];

    public string Name => provider == LanguageModels.Scripted ? "scripted" : provider.ToLowerInvariant();

    public string Provider => provider;

    public Task CheckKeyAsync(CancellationToken ct) => Task.CompletedTask;

    public Task CheckCreditAsync(Action<ModelUsage>? used, CancellationToken ct)
    {
        used?.Invoke(Counted("Reply with the one word OK.Are you there?", "OK"));
        return Task.CompletedTask;
    }

    public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => used is null ? this : new Metered(this, used);

    public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
        StreamTextAsync(instructions, input, null, ct);

    public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
        Task.FromResult(Json(instructions, input, null));

    /// <summary>The name every Picture is given: the scripted model doesn't look at it.</summary>
    public const string PictureConcept = "Pumice";

    public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
        Task.FromResult(PictureJson(instructions, input, null));

    private string PictureJson(string instructions, string input, Action<ModelUsage>? used)
    {
        string json = instructions.StartsWith(JourneyPlans.PictureRules, StringComparison.Ordinal)
            ? JourneyPlans.Scripted(input, PictureConcept)
            : JsonSerializer.Serialize(new { name = PictureConcept });
        used?.Invoke(Counted(instructions + input, json));
        return json;
    }

    /// <summary>About as many tokens as a real model would count.</summary>
    private ModelUsage Counted(string sent, string written) =>
        new(provider, Name, (sent.Length + 3) / 4, (written.Length + 3) / 4);

    /// <summary>Only the first scripted provider runs out: the spare is the one to switch to.</summary>
    private void FailIfOutOfQuota(string concept)
    {
        if (provider == LanguageModels.Scripted && concept.Contains("out of quota", StringComparison.OrdinalIgnoreCase))
        {
            throw new LanguageModelException(
                $"{provider} says this account is out of credit or quota.", problem: ModelProblem.OutOfQuota, provider: provider);
        }
    }

    private async IAsyncEnumerable<string> StreamTextAsync(
        string instructions, string input, Action<ModelUsage>? used, [EnumeratorCancellation] CancellationToken ct)
    {
        string concept = ConceptIn(input);
        FailIfOutOfQuota(concept);
        string text = AsksForDiagram(input) is { } diagram
            ? diagram
            : input.Contains("The journey began at:")
            ? $"The scripted model chats about the whole journey, from {concept} on, whatever was said."
            : input.Contains("The reader says:")
            ? $"The scripted model chats about {concept} with this reply, whatever was said."
            : input.Contains("is being written afresh")
            ? $"{concept} is written afresh here by the scripted model, as a newer model or new Sources would write it again."
            : input.Contains("The reader asks:")
            ? "The scripted model answers every question with this sentence, whatever was asked."
            : input.Contains("Already written:")
            ? $"""

               ### More about {concept}

               This Section was added by the scripted model when more was asked for. It says nothing new about {concept}.
               """
            : $"""
               {concept} is explained here by the scripted model, which writes the same few sentences for every Concept so
               that the app can be tried without an AI provider.

               Nothing in this text is true. The Related Topics below come from a fixed list of words about volcanoes.
               """;
        if (input.Contains("<passages>"))
        {
            // Cites the first passage, and a number nobody issued, which the server takes out.
            text += """


                    This sentence stands in for one drawn from Wikipedia.[1] This one cites a passage that was never given.[99]
                    """;
        }

        // Where topics may be suggested, a message that has the word "suggest" gets one the map has and one it lacks.
        if (instructions.Contains("<suggest>") && SaidIn(input).Contains("suggest", StringComparison.OrdinalIgnoreCase))
        {
            text += $"\n\n<suggest>\n{Topics[0]} | It waits on the map | {concept}\nMagma chamber | Where it all begins | {concept}\n</suggest>";
        }

        foreach (string? word in WordsAndSpaces().Matches(text).Select(m => m.Value))
        {
            await Task.Delay(5, ct);
            yield return word;
        }
        used?.Invoke(Counted(instructions + input, text));
    }

    private string Json(string instructions, string input, Action<ModelUsage>? used)
    {
        string json = instructions.StartsWith(JourneyPlans.Rules, StringComparison.Ordinal) ? JourneyPlans.Scripted(input)
            : instructions == JourneyRelationships.Rules ? JourneyRelationships.Scripted(input)
            : instructions == JourneyDating.Rules ? JourneyDating.Scripted(input)
            : instructions == JourneyDating.EraRules || instructions == JourneyDating.RevisingRules ? JourneyDating.ScriptedEras(input)
            : instructions == ArticleChoice.Rules ? """{ "article": 1 }"""
            : instructions == ConceptGenerator.SummaryRules ? SummaryJson(input)
            : instructions == HopRepair.Rules ? HopRepair.Scripted(input)
            : instructions == HopChecks.Rules ? HopChecks.Scripted(input)
            : instructions == CitationCheck.Rules ? CitationsJson(input)
            : JsonFor(input);
        used?.Invoke(Counted(instructions + input, json));
        return json;
    }

    private string SummaryJson(string input)
    {
        string concept = ConceptIn(input);
        FailIfOutOfQuota(concept);
        return JsonSerializer.Serialize(new { summary = $"A scripted summary of {concept}, written afresh." }, JsonSerializerOptions.Web);
    }

    /// <summary>
    /// Finds that every Passage supports its sentence, quoting how it starts. In a text that says "unsupported", as one about
    /// a Concept of that name does, it finds that none does, so that citations can be seen to go.
    /// </summary>
    private static string CitationsJson(string input)
    {
        string text = Regex.Match(input, @"<written>\s*(.*?)\s*</written>", RegexOptions.Singleline, TimeSpan.FromSeconds(1)).Groups[1].Value;
        bool unsupported = text.Contains("unsupported", StringComparison.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(new
        {
            checks = Regex.Matches(input, @"^(\d+): passage \[(\d+)\]\r?$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).Select(m => new
            {
                citation = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                quote = unsupported ? "" : Regex.Match(input, $@"^\[{m.Groups[2].Value}\] .*\n(.{{1,60}})(?!\w)", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).Groups[1].Value,
            }),
        }, JsonSerializerOptions.Web);
    }

    private string JsonFor(string input)
    {
        string concept = ConceptIn(input);
        FailIfOutOfQuota(concept);
        var taken = Listed(input, "Already on the map").Concat(Listed(input, "Already offered"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Words short enough to be a name on the map are their own name. Longer ones, such as a whole paragraph, are
        // named from the list, as a real model would name what they are about.
        if (Regex.Match(input, @"^\s*The reader highlighted: (.+)$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)) is { Success: true } highlighted
            && MapLimits.Line(highlighted.Groups[1].Value, MapLimits.Name) is { } words)
        {
            return JsonSerializer.Serialize(
                new RelatedTopic(words, "You highlighted it"), JsonSerializerOptions.Web);
        }
        // Words to start a journey from are its name, as highlighted words are.
        if (Regex.Match(input, @"Words to start a journey from:\s*<words>\s*(.+?)\s*</words>", RegexOptions.Singleline, TimeSpan.FromSeconds(1))
            is { Success: true } starting)
        {
            return JsonSerializer.Serialize(new
            {
                name = MapLimits.Line(starting.Groups[1].Value, MapLimits.Name) ?? Topics.Last(t => !taken.Contains(t)),
            }, JsonSerializerOptions.Web);
        }
        // Words from a Chat are their own name, as highlighted words are, and go under the Concept the Chat is about.
        if (Regex.Match(input, @"Words from the chat:\s*<words>\s*(.+?)\s*</words>", RegexOptions.Singleline, TimeSpan.FromSeconds(1))
            is { Success: true } chatted)
        {
            return JsonSerializer.Serialize(new
            {
                name = MapLimits.Line(chatted.Groups[1].Value, MapLimits.Name) ?? Topics.Last(t => !taken.Contains(t)),
                why = "You found it in your Chat",
                under = concept,
            }, JsonSerializerOptions.Web);
        }
        if (input.Contains(BridgePlans.Marker))
        {
            return BridgeJson(input);
        }
        if (input.Contains(BridgePlans.MarkerBetween))
        {
            return BridgeBetweenJson(input);
        }
        if (input.Contains("Name the one topic"))
        {
            return JsonSerializer.Serialize(
                new RelatedTopic(Topics.Last(t => !taken.Contains(t)), "Named by the scripted model"), JsonSerializerOptions.Web);
        }
        // The first item near a Concept tied to one, so that following a topic tied to its item can be tried.
        string near = Regex.Match(input, @"Near this Concept there are.+?<passages>\s*(.+?) \(", RegexOptions.Singleline, TimeSpan.FromSeconds(1))
            .Groups[1].Value;
        return JsonSerializer.Serialize(new
        {
            summary = $"A scripted summary of {concept}.",
            subject = nameof(Subject.EarthAndSpace),
            // A made-up word no text holds, so that search can be seen to find a Concept by another name alone.
            otherNames = new[] { $"{concept}ite" },
            relatedTopics = (near.Length > 0 ? Topics.Prepend(near) : Topics)
                .Where(t => !taken.Contains(t) && !t.Equals(concept, StringComparison.OrdinalIgnoreCase))
                .Select(t => new { name = t, why = "From the scripted model's list" }),
            crossLinks = Array.Empty<object>(),
        }, JsonSerializerOptions.Web);
    }

    /// <summary>
    /// The fewest Hops asked for, through topics from <see cref="Topics"/> not on the map, from the stone asked for or the
    /// first numbered. A Loose topic whose name says "nowhere" has no Bridge. One whose name says "elusive" gets only
    /// Bridges too long for the map until one more try, so that the first try reaches its cap; one whose name says
    /// "unreachable" gets them on one more try too.
    /// </summary>
    private static string BridgeJson(string input)
    {
        string loose = Regex.Match(input, @"<loose>\s*(.+?)\s*$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).Groups[1].Value;
        if (loose.Contains("unreachable", StringComparison.OrdinalIgnoreCase)
            || (loose.Contains("elusive", StringComparison.OrdinalIgnoreCase) && !input.Contains(BridgePlans.MoreMarker)))
        {
            return JsonSerializer.Serialize(new
            {
                from = 1,
                hops = Enumerable.Range(1, BridgeSettings.MostHops + 1)
                    .Select(i => new { name = $"Step {i} towards {loose}", label = "leads to", why = "A step too many" }),
                looseOtherNames = Array.Empty<string>(),
                noBridge = "",
            }, JsonSerializerOptions.Web);
        }

        if (loose.Contains("nowhere", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new
            {
                from = 0,
                hops = Array.Empty<object>(),
                looseOtherNames = Array.Empty<string>(),
                noBridge = $"Nothing leads to {loose} this closely, as far as the scripted model knows.",
            }, JsonSerializerOptions.Web);
        }

        var hops = Regex.Match(input, @"^Hops: (?:at most (\d+)|from (\d+) to \d+)", RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        int count = int.Parse(hops.Groups[1].Success ? hops.Groups[1].Value : hops.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        var start = Regex.Match(input, @"^Start at: (\d+)$", RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        var taken = Regex.Matches(input, @"^\d+\. (.+?)(?: — | Under: |$)", RegexOptions.Multiline, TimeSpan.FromSeconds(1))
            .Select(m => m.Groups[1].Value.Trim()).Append(loose).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = Topics.Where(t => !taken.Contains(t)).Take(count - 1).Append(loose);
        return JsonSerializer.Serialize(new
        {
            from = start.Success ? int.Parse(start.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 1,
            hops = names.Select(n => new { name = n, label = "leads to", why = "A step on the scripted model's bridge" }),
            looseOtherNames = Array.Empty<string>(),
            noBridge = "",
        }, JsonSerializerOptions.Web);
    }

    /// <summary>
    /// For a Bridge between two Concepts: the fewest Hops asked for, through topics from <see cref="Topics"/> neither on
    /// the map nor on the way that joins the two now, ending on the second. The reader's steer picks what goes wrong: one
    /// that says "nowhere" has no Bridge; "straight" joins the two with no stone between; "back" goes through the way
    /// that joins them, by another name of a Concept on it; "elusive" gives Bridges too long for the map until one more try, and "unreachable" on one more
    /// try too.
    /// </summary>
    private static string BridgeBetweenJson(string input)
    {
        string Line(string label) =>
            Regex.Match(input, $@"^{label}: (.+?)\s*$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).Groups[1].Value;
        string to = Line("To");
        string steer = Line("The way the reader would like it to go");
        var way = Regex.Match(input, @"<way>\s*(.*?)\s*</way>", RegexOptions.Singleline, TimeSpan.FromSeconds(1)).Groups[1].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.TrimEnd('.').Split(", ")).SelectMany(p => new[] { p[0], p[^1] }).Distinct().ToList();
        string from = Line("From");
        string[] others = Regex.Match(input, @"<others>\s*(.*?)\s*</others>", RegexOptions.Singleline, TimeSpan.FromSeconds(1)).Groups[1].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        static object Answer(IEnumerable<string> names, string noBridge = "") => new
        {
            hops = names.Select(n => new { name = n, label = "leads to", why = "A step on the scripted model's bridge" }),
            noBridge,
        };

        if (steer.Contains("unreachable", StringComparison.OrdinalIgnoreCase)
            || (steer.Contains("elusive", StringComparison.OrdinalIgnoreCase) && !input.Contains(BridgePlans.MoreMarker)))
        {
            return JsonSerializer.Serialize(
                Answer(Enumerable.Range(1, BridgeSettings.MostHops + 1).Select(i => $"Step {i} towards {to}")), JsonSerializerOptions.Web);
        }

        if (steer.Contains("nowhere", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(
                Answer([], $"No other way leads to {to} this closely, as far as the scripted model knows."), JsonSerializerOptions.Web);
        }

        if (steer.Contains("straight", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(Answer([to]), JsonSerializerOptions.Web);
        }

        var hops = Regex.Match(input, @"^Hops: (?:exactly (\d+)|from (\d+) to \d+)", RegexOptions.Multiline, TimeSpan.FromSeconds(1));
        int count = int.Parse(hops.Groups[1].Success ? hops.Groups[1].Value : hops.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (steer.Contains("back", StringComparison.OrdinalIgnoreCase)
            && way.Find(n => n != from && n != to) is { } onWay)
        {
            // The scripted model gives each Concept it writes the other name "…ite".
            return JsonSerializer.Serialize(Answer([$"{onWay}ite", to]), JsonSerializerOptions.Web);
        }

        var taken = Regex.Matches(input, @"^\d+\. (.+?)(?: — | Under: |$)", RegexOptions.Multiline, TimeSpan.FromSeconds(1))
            .Select(m => m.Groups[1].Value.Trim()).Concat(way).Concat(others).Append(to).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return JsonSerializer.Serialize(
            Answer(Topics.Where(t => !taken.Contains(t)).Take(count - 1).Append(to)), JsonSerializerOptions.Web);
    }

    /// <summary>
    /// The Diagram the reader asks for in a Chat or a Question, when what they say has the word "diagram" or "timeline" in
    /// it: only what they say now, as the Chat so far may have asked for one too.
    /// </summary>
    private static string? AsksForDiagram(string input)
    {
        string said = SaidIn(input);
        string? drawn = said.Contains("timeline", StringComparison.OrdinalIgnoreCase)
            ? "timeline\n79 : Vesuvius\n1883 : Krakatoa"
            : said.Contains("diagram", StringComparison.OrdinalIgnoreCase)
            ? "flowchart LR\nA[Magma rises] --> B[Gas escapes]"
            : null;
        return drawn is null ? null : $"The scripted model draws this whatever was asked.\n\n```mermaid\n{drawn}\n```";
    }

    /// <summary>What the reader says now in a Chat, or asks.</summary>
    private static string SaidIn(string input)
    {
        var asked = Regex.Match(input, @"^\s*The reader (?:says:\s*<message>\s*(.*?)\s*</message>|asks: (.*?)$)",
            RegexOptions.Multiline | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        return asked.Groups[1].Value + asked.Groups[2].Value;
    }

    private static string ConceptIn(string input) => ConceptLine().Match(input) is { Success: true } m
        ? m.Groups[1].Value.Trim()
        : "This Concept";

    private static IEnumerable<string> Listed(string input, string label) =>
        Regex.Match(input, $@"^\s*{label}: (.*)$", RegexOptions.Multiline, TimeSpan.FromSeconds(1)) is { Success: true } m
            ? m.Groups[1].Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];

    [GeneratedRegex(@"^\s*(?:Concept|The journey began at): (.*)$", RegexOptions.Multiline)]
    private static partial Regex ConceptLine();

    [GeneratedRegex(@"\s*\S+")]
    private static partial Regex WordsAndSpaces();

    /// <summary>One request's model, which tells what each call used.</summary>
    private sealed class Metered(ScriptedLanguageModel model, Action<ModelUsage> used) : ILanguageModel
    {
        public string Name => model.Name;

        public ILanguageModel ForRequest(Action<ModelUsage>? used = null) => model.ForRequest(used);

        public IAsyncEnumerable<string> StreamTextAsync(string instructions, string input, CancellationToken ct) =>
            model.StreamTextAsync(instructions, input, used, ct);

        public Task<string> GetJsonAsync(string instructions, string input, string jsonSchema, CancellationToken ct) =>
            Task.FromResult(model.Json(instructions, input, used));

        public Task<string> GetJsonAsync(string instructions, string input, Picture picture, string jsonSchema, CancellationToken ct) =>
            Task.FromResult(model.PictureJson(instructions, input, used));
    }
}
