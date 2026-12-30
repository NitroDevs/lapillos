namespace Lapillos;

public sealed partial class WikipediaClient
{
    // At most nine titles, hence at most 81 links. Ask once for the whole Bridge. Only exact
    // article titles count, allowing MediaWiki's normalization but skipping ambiguous names.
    public async Task<bool?[]> LinksAsync(IReadOnlyList<string> names, CancellationToken ct)
    {
        bool?[] results = new bool?[names.Count - 1];
        // Removing a forbidden character could change the subject (C# to C). Keep each
        // original position so skipping a title never creates a Hop across it.
        bool[] eligible = names.Select(name => name.AsSpan().IndexOfAny("#<>[]|{}") < 0).ToArray();
        if (!Enumerable.Range(0, results.Length).Any(i => eligible[i] && eligible[i + 1]))
        {
            return results;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            string titles = string.Join('|', names.Where((_, i) => eligible[i]).Distinct());
            var json = await GetAsync(new()
            {
                ["titles"] = titles,
                ["prop"] = "links|pageprops|info",
                ["ppprop"] = "disambiguation",
                ["pltitles"] = titles,
                ["pllimit"] = "max",
                ["plnamespace"] = "0",
            }, limit.Token);
            var query = json.GetProperty("query");
            var normalized = new Dictionary<string, string>();
            if (query.TryGetProperty("normalized", out var changes))
            {
                foreach (var change in changes.EnumerateArray())
                {
                    normalized[change.GetProperty("from").GetString()!] = change.GetProperty("to").GetString()!;
                }
            }

            var articles = new Dictionary<string, HashSet<string>>();
            foreach (var page in query.GetProperty("pages").EnumerateArray())
            {
                if (page.TryGetProperty("redirect", out _) || !page.TryGetProperty("pageid", out _) || page.GetProperty("ns").GetInt32() != 0
                    || (page.TryGetProperty("pageprops", out var props) && props.TryGetProperty("disambiguation", out _)))
                {
                    continue;
                }

                var links = new HashSet<string>();
                if (page.TryGetProperty("links", out var list))
                {
                    foreach (var link in list.EnumerateArray())
                    {
                        links.Add(link.GetProperty("title").GetString()!);
                    }
                }

                articles[page.GetProperty("title").GetString()!] = links;
            }

            for (int i = 0; i < results.Length; i++)
            {
                if (!eligible[i] || !eligible[i + 1])
                {
                    continue;
                }

                string a = normalized.GetValueOrDefault(names[i], names[i]);
                string b = normalized.GetValueOrDefault(names[i + 1], names[i + 1]);
                if (a != b && articles.TryGetValue(a, out var first) && articles.TryGetValue(b, out var second))
                {
                    results[i] = first.Contains(b) || second.Contains(a);
                }
            }
        }
        catch (Exception e) when (IsWikipediasFault(e) || e is ArgumentException or FormatException)
        {
            _log.LogWarning("Skipped Wikipedia links for a Bridge ({Failure})", FailureOf(e));
        }

        return results;
    }
}
