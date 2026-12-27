using System.Globalization;
using System.Text.Json.Serialization;

using Microsoft.EntityFrameworkCore;

namespace Lapillos;

/// <summary>A model's price, in US dollars for a million tokens.</summary>
/// <param name="CachedInput">For input the provider kept from an earlier call. Charged as other input when not set.</param>
public record ModelPrice(decimal Input, decimal Output, decimal? CachedInput = null)
{
    /// <summary>What the tokens cost, an estimate: the provider's own bill is what counts.</summary>
    public decimal CostOf(ModelUsage used) =>
        (((used.InputTokens - used.CachedInputTokens) * Input) + (used.CachedInputTokens * (CachedInput ?? Input))
            + (used.OutputTokens * Output)) / 1_000_000m;
}

/// <summary>
/// What each model costs, from the settings. <c>Prices:{model}</c> gives a model's price by its name, as the provider
/// names it, with <c>Changes:{yyyy-MM-dd}</c> for a price that changes on a known day. <c>{Provider}:Prices</c>, such
/// as <c>Gemini:Prices:Input</c>, gives the price of whatever model that provider writes with, and comes first: it
/// can be set as an environment variable, which a model's name can't always be part of. <c>WebSearchPrices:{Provider}</c>
/// gives a provider's fee for a thousand of its web searches, which it charges beside the tokens.
/// </summary>
public class ModelPrices
{
    private readonly Dictionary<string, List<(DateTime From, ModelPrice Price)>> _byModel;
    private readonly Dictionary<string, ModelPrice> _byProvider;
    private readonly Dictionary<string, decimal> _webSearches;

    private ModelPrices(
        Dictionary<string, List<(DateTime, ModelPrice)>> byModel, Dictionary<string, ModelPrice> byProvider,
        Dictionary<string, decimal> webSearches) =>
        (_byModel, _byProvider, _webSearches) = (byModel, byProvider, webSearches);

    /// <summary>Throws <see cref="SettingsException"/>, naming every price to fix, when any can't be read.</summary>
    public static ModelPrices Read(IConfiguration config)
    {
        var problems = new List<string>();
        var byModel = new Dictionary<string, List<(DateTime, ModelPrice)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in config.GetSection("Prices").GetChildren())
        {
            List<(DateTime, ModelPrice)> prices = [];
            if (PriceIn(model, problems) is { } price)
            {
                prices.Add((DateTime.MinValue, price));
            }

            foreach (var change in model.GetSection("Changes").GetChildren())
            {
                if (!DateTime.TryParseExact(change.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var from))
                {
                    problems.Add($"{change.Path} is not a day. Write it as yyyy-MM-dd, such as 2027-01-01.");
                }
                else if (PriceIn(change, problems) is { } changed)
                {
                    prices.Add((from, changed));
                }
            }
            if (prices.Count > 0)
            {
                byModel[model.Key] = [.. prices.OrderBy(p => p.Item1)];
            }
        }

        var byProvider = new Dictionary<string, ModelPrice>(StringComparer.OrdinalIgnoreCase);
        foreach (string? provider in LanguageModels.Providers.Append(LanguageModels.Scripted))
        {
            if (PriceIn(config.GetSection($"{provider}:Prices"), problems) is { } price)
            {
                byProvider[provider] = price;
            }
        }

        var webSearches = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var fee in config.GetSection("WebSearchPrices").GetChildren())
        {
            if (AmountIn(fee, "a thousand web searches, such as 10", problems) is { } amount)
            {
                webSearches[fee.Key] = amount;
            }
        }

        if (problems.Count > 0)
        {
            throw new SettingsException(problems);
        }

        return new(byModel, byProvider, webSearches);
    }

    /// <summary>The price at the time of a call, or nothing when none is set for the model.</summary>
    public ModelPrice? For(string provider, string model, DateTime at) =>
        _byProvider.GetValueOrDefault(provider)
        ?? _byModel.GetValueOrDefault(model)?.LastOrDefault(p => p.From <= at).Price;

    /// <summary>
    /// What a call cost by the prices at the time, the provider's fee for its web searches included, or nothing when no
    /// price is set for the model. A fee that isn't set counts as nothing.
    /// </summary>
    public decimal? CostOf(ModelUsage used, DateTime at) =>
        For(used.Provider, used.Model, at)?.CostOf(used)
        + (used.WebSearches * _webSearches.GetValueOrDefault(used.Provider) / 1_000m);

    /// <summary>A price given as Input and Output, and CachedInput if it is cheaper. Nothing when none of it is set.</summary>
    private static ModelPrice? PriceIn(IConfigurationSection section, List<string> problems)
    {
        decimal? Read(string name) => AmountIn(section.GetSection(name), "a million tokens, such as 0.75", problems);

        var (input, output, cached) = (Read("Input"), Read("Output"), Read("CachedInput"));
        if (input is null && output is null && cached is null)
        {
            return null;
        }

        if (input is null || output is null)
        {
            problems.Add($"{section.Path} needs both Input and Output, in US dollars for a million tokens.");
            return null;
        }
        return new(input.Value, output.Value, cached);
    }

    /// <summary>An amount in US dollars, 0 or more, or nothing when it isn't set. Anything else is a problem.</summary>
    /// <param name="per">What the amount is for, with an example, to say how to fix it.</param>
    private static decimal? AmountIn(IConfigurationSection setting, string per, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(setting.Value))
        {
            return null;
        }

        if (decimal.TryParse(setting.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number) && number >= 0)
        {
            return number;
        }

        problems.Add($"{setting.Path} is \"{setting.Value}\". Set it to the price in US dollars for {per}.");
        return null;
    }
}

/// <summary>
/// One call to an AI provider: what it used, and what it cost by the price set for its model at the time. Kept when
/// the journey or Concept it was for is deleted, so that the totals still count it.
/// </summary>
public class ModelCall(
    DateTime at, string provider, string model, long inputTokens, long cachedInputTokens, long outputTokens,
    long reasoningTokens, decimal? cost)
{
#pragma warning disable S1144 // EF Core sets it.
    public long Id { get; private set; }
#pragma warning restore S1144
    public DateTime At { get; private set; } = at;
    public string Provider { get; private set; } = provider;
    public string Model { get; private set; } = model;
    /// <summary>What the reader asked for. Empty for a Retry of a provider that ran out of quota.</summary>
    public RequestKind? Kind { get; init; }
    /// <summary>Empty for a Retry, or once the journey is deleted.</summary>
    public Guid? JourneyId { get; set; }
    /// <summary>The Concept the reader asked at. Empty for a Retry, or once the Concept is deleted.</summary>
    public int? ConceptId { get; set; }
    /// <summary>The Person who asked, whoever owns the journey. Kept when they are removed.</summary>
    public Guid? PersonId { get; init; }
    /// <summary>The <see cref="AgentToken"/> it was asked for through, if an agent asked. Empty once it is revoked.</summary>
    public Guid? AgentTokenId { get; init; }
    public long InputTokens { get; private set; } = inputTokens;
    public long CachedInputTokens { get; private set; } = cachedInputTokens;
    /// <summary>The model's thinking included.</summary>
    public long OutputTokens { get; private set; } = outputTokens;
    public long ReasoningTokens { get; private set; } = reasoningTokens;
    /// <summary>In US dollars, an estimate. Empty when no price was set for the model.</summary>
    public decimal? Cost { get; private set; } = cost;
}

/// <summary>What some calls to the AI cost.</summary>
/// <param name="Cost">In US dollars, an estimate. Leaves out calls to models with no price set.</param>
/// <param name="Unpriced">Calls to models with no price set, whose cost isn't known.</param>
public record CostView(decimal Cost, long InputTokens, long OutputTokens, int Calls, int Unpriced)
{
    /// <summary>No calls at all.</summary>
    public static CostView None { get; } = new(0, 0, 0, 0, 0);
}

/// <summary>What one Concept cost, for every request made at it.</summary>
public record ConceptCostView(string ConceptId, CostView Cost);

/// <summary>What one model cost.</summary>
public record ModelCostView(string Provider, string Model, CostView Cost);

/// <summary>What one kind of request cost.</summary>
/// <param name="Kind">Empty for calls recorded with no kind.</param>
public record KindCostView([property: JsonConverter(typeof(CamelCaseEnum<RequestKind>))] RequestKind? Kind, CostView Cost);

/// <summary>What a Knowledge Journey has cost so far, in all, Concept by Concept, by model and by kind of request.</summary>
/// <param name="Kinds">Each kind of request's share, the dearest first.</param>
public record JourneyCostsView(
    CostView Total, IReadOnlyList<ConceptCostView> Concepts, IReadOnlyList<ModelCostView> Models, IReadOnlyList<KindCostView> Kinds);

/// <summary>What the AI has cost the whole app, deleted journeys and Retries included.</summary>
/// <param name="ThisMonth">Since the start of this calendar month, in UTC, as providers bill.</param>
/// <param name="Today">Since midnight in <paramref name="TimeZone"/>: what a Daily cap counts.</param>
/// <param name="TimeZone">The IANA name of the time zone whose midnight today started at.</param>
/// <param name="People">Each Person's share, for the People who have asked for anything, removed People included.</param>
/// <param name="DailyCap">What may be spent in a day, or nothing when the server has no Daily cap.</param>
public record SpendingView(
    CostView Total, CostView ThisMonth, CostView Today, string TimeZone, IReadOnlyList<ModelCostView> Models, IReadOnlyList<PersonCostView> People,
    AppDailyCapView? DailyCap = null);

/// <summary>One Person's share of what the AI has cost the app.</summary>
public record PersonCostView(Guid Id, string Name, bool Removed, CostView Total, CostView ThisMonth, CostView Today);

/// <summary>What one Person's own requests have cost, in all of their journeys.</summary>
/// <param name="ThisMonth">Since the start of this calendar month, in UTC.</param>
/// <param name="Today">Since midnight in <paramref name="TimeZone"/>: what a Daily cap counts.</param>
/// <param name="TimeZone">The IANA name of the time zone whose midnight today started at.</param>
/// <param name="DailyCap">What they may spend in a day, or nothing when the server has no Daily cap.</param>
public record PersonCostsView(CostView Total, CostView ThisMonth, CostView Today, string TimeZone, DailyCapView? DailyCap = null);

/// <summary>Records what each call to the AI used and cost, and adds it up.</summary>
public class Spending(IServiceScopeFactory scopes, ModelPrices prices, TimeProvider time, ILogger<Spending> log)
{
    /// <summary>Records calls made for a reader's request at a Concept, or for a Retry when it names none.</summary>
    /// <param name="personId">The Person who asked.</param>
    public async Task RecordAsync(
        IEnumerable<ModelUsage> calls, Guid? personId, Guid? journeyId = null, int? conceptId = null, RequestKind? kind = null,
        Func<int, int?>? mergedInto = null)
    {
        var at = time.GetUtcNow().UtcDateTime;
        List<ModelCall> rows = [.. calls.Select(u => new ModelCall(
            at, u.Provider, u.Model, u.InputTokens, u.CachedInputTokens, u.OutputTokens, u.ReasoningTokens,
            prices.CostOf(u, at))
        {
            Kind = kind, JourneyId = journeyId, ConceptId = conceptId, PersonId = personId,
        })];
        if (rows.Count == 0)
        {
            return;
        }

        try
        {
            await SaveAsync(rows);
        }
        catch (DbUpdateException) when (conceptId is { } gone && mergedInto?.Invoke(gone) is { } into)
        {
            // It was merged away as this was saved. Each merge leads on to a Concept that is still there or was merged in turn.
            await RecordAsync(calls, personId, journeyId, into, kind, mergedInto);
        }
        catch (DbUpdateException)
        {
            // The journey was deleted while it was being written. The money was spent all the same.
            foreach (var row in rows)
            {
                (row.JourneyId, row.ConceptId) = (null, null);
            }

            try
            {
                await SaveAsync(rows);
            }
            catch (DbUpdateException e)
            {
                log.LogError(e, "What {Count} calls to the AI cost couldn't be recorded", rows.Count);
            }
        }
    }

    /// <summary>What these calls cost by the prices set now, a call whose model has no price counting as nothing.</summary>
    public decimal CostOf(IEnumerable<ModelUsage> calls)
    {
        var at = time.GetUtcNow().UtcDateTime;
        return calls.Sum(u => prices.CostOf(u, at) ?? 0m);
    }

    /// <summary>The price set now for a provider's model, or nothing when none is.</summary>
    public ModelPrice? PriceOf(string provider, string model) => prices.For(provider, model, time.GetUtcNow().UtcDateTime);

    private async Task SaveAsync(List<ModelCall> rows)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LapillosDb>();
        db.ModelCalls.AddRange(rows);
        await db.SaveChangesAsync();
    }

    /// <summary>What one Owner's Knowledge Journey has cost, or nothing if there is no such journey for them.</summary>
    public static async Task<JourneyCostsView?> ForJourneyAsync(LapillosDb db, Guid id, Guid ownerId, CancellationToken ct)
    {
        if (!await db.Journeys.AnyAsync(j => j.Id == id && j.OwnerId == ownerId, ct))
        {
            return null;
        }

        var calls = db.ModelCalls.Where(c => c.JourneyId == id);
        var concepts = await calls.Where(c => c.ConceptId != null).GroupBy(c => c.ConceptId!.Value)
            .Select(g => new
            {
                ConceptId = g.Key,
                Totals = new Totals(
                    g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)),
            }).ToListAsync(ct);
        return new(
            await TotalAsync(calls, ct),
            [.. concepts.OrderBy(c => c.ConceptId).Select(c => new ConceptCostView(View.Id(c.ConceptId), c.Totals.ToView()))],
            await ByModelAsync(calls, ct),
            await ByKindAsync(calls, ct));
    }

    /// <summary>
    /// What a journey has cost, for its overview: in all, by kind of request, and by day, as <paramref name="dayOf"/> names
    /// the day of a call. The caller checks that the Person is its owner.
    /// </summary>
    public static async Task<JourneyOverview.CostsPart> ForOverviewAsync(
        LapillosDb db, Guid id, Func<DateTime, string> dayOf, CancellationToken ct)
    {
        var calls = db.ModelCalls.AsNoTracking().Where(c => c.JourneyId == id);
        var each = await calls.Select(c => new { c.At, c.Cost, c.InputTokens, c.OutputTokens }).ToListAsync(ct);
        return new(
            await TotalAsync(calls, ct),
            await ByKindAsync(calls, ct),
            [.. each.GroupBy(c => dayOf(c.At)).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new JourneyOverview.CostDayPart(g.Key, new(
                    g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null))))]);
    }

    /// <summary>What a Person's overview shows of money, and what each journey cost for its rows.</summary>
    /// <param name="ByJourney">For each of the Person's own journeys, every Person's requests in it.</param>
    /// <param name="Yours">For each journey that still is, the Person's own requests in it, whoever owns it.</param>
    public sealed record PersonOverviewCosts(
        PersonOverview.SpendingPart Spending, Dictionary<Guid, CostView> ByJourney, Dictionary<Guid, CostView> Yours);

    /// <summary>
    /// What a Person's own requests have cost, everywhere, for their overview: in all, this month in UTC, each of the past
    /// months in the time zone, by kind and by model; and what each journey cost, for their rows.
    /// </summary>
    public static async Task<PersonOverviewCosts> ForPersonOverviewAsync(
        LapillosDb db, Guid personId, DateTime now, TimeZoneInfo zone, CancellationToken ct)
    {
        var theirs = db.ModelCalls.AsNoTracking().Where(c => c.PersonId == personId);
        var month = MonthOf(now);
        var months = PersonOverview.MonthsBefore(now, zone);
        // A little more than the months shown, however far the time zone is from UTC; calls outside them are dropped below.
        var since = now.AddMonths(-PersonOverview.MonthsShown).AddDays(-2);
        var recent = await theirs.Where(c => c.At >= since)
            .Select(c => new { c.At, c.Cost, c.InputTokens, c.OutputTokens }).ToListAsync(ct);
        var byMonth = recent.GroupBy(c => PersonOverview.MonthOf(c.At, zone)).ToDictionary(g => g.Key, g => new CostView(
            g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)));
        // Calls with no journey and no kind, or naming a Picture, were made for no journey: Retries, checks of a provider
        // out of credit, and Pictures named before a journey began. Other requests with no journey were in one since
        // deleted, and those in a journey the Person may no longer read are counted with them, without its name.
        var forNone = theirs.Where(c => c.JourneyId == null && (c.Kind == null || c.Kind == RequestKind.Picture));
        var unlisted = theirs.Where(c => c.JourneyId == null
            ? c.Kind != null && c.Kind != RequestKind.Picture
            : !db.Journeys.Any(j => j.Id == c.JourneyId && (j.OwnerId == personId || j.Sharing != Sharing.Private)));

        var spending = new PersonOverview.SpendingPart(
            await TotalAsync(theirs, ct),
            await TotalAsync(theirs.Where(c => c.At >= month), ct),
            [.. months.Select(m => new PersonOverview.MonthPart(m, byMonth.GetValueOrDefault(m) ?? CostView.None))],
            await ByKindAsync(theirs, ct),
            await ByModelAsync(theirs, ct),
            await TotalAsync(unlisted, ct),
            await TotalAsync(forNone, ct));
        return new(
            spending,
            // From the Person's own journeys to their calls, by the index on JourneyId, not through everyone's calls.
            await ByJourneyAsync(
                db.Journeys.Where(j => j.OwnerId == personId)
                    .Join(db.ModelCalls.AsNoTracking(), j => (Guid?)j.Id, c => c.JourneyId, (_, c) => c), ct),
            await ByJourneyAsync(theirs, ct));
    }

    /// <summary>What the AI has cost the whole app, in all, this month and today, and each Person's share.</summary>
    /// <param name="zone">Whose midnight today started at.</param>
    public static async Task<SpendingView> AllAsync(LapillosDb db, DateTime now, TimeZoneInfo zone, CancellationToken ct)
    {
        var month = MonthOf(now);
        var thisMonth = db.ModelCalls.Where(c => c.At >= month);
        var day = DailyCap.DayOf(now, zone).Start;
        var today = db.ModelCalls.Where(c => c.At >= day);
        var total = await ByPersonAsync(db.ModelCalls, ct);
        var monthly = await ByPersonAsync(thisMonth, ct);
        var daily = await ByPersonAsync(today, ct);
        var people = await db.People.AsNoTracking().Where(p => total.Keys.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, Removed = p.RemovedAt != null }).ToListAsync(ct);
        return new(
            await TotalAsync(db.ModelCalls, ct),
            await TotalAsync(thisMonth, ct),
            await TotalAsync(today, ct),
            zone.Id,
            await ByModelAsync(db.ModelCalls, ct),
            [.. people
                .Select(p => new PersonCostView(
                    p.Id, p.Name, p.Removed, total[p.Id], monthly.GetValueOrDefault(p.Id) ?? CostView.None,
                    daily.GetValueOrDefault(p.Id) ?? CostView.None))
                .OrderByDescending(p => p.ThisMonth.Cost).ThenByDescending(p => p.Total.Cost).ThenBy(p => p.Name, StringComparer.CurrentCulture)]);
    }

    /// <summary>What one Person's own requests have cost, in all, this month and today.</summary>
    /// <param name="zone">Whose midnight today started at.</param>
    public static async Task<PersonCostsView> ForPersonAsync(
        LapillosDb db, Guid personId, DateTime now, TimeZoneInfo zone, CancellationToken ct)
    {
        var (month, day) = (MonthOf(now), DailyCap.DayOf(now, zone).Start);
        var theirs = db.ModelCalls.Where(c => c.PersonId == personId);
        return new(
            await TotalAsync(theirs, ct), await TotalAsync(theirs.Where(c => c.At >= month), ct),
            await TotalAsync(theirs.Where(c => c.At >= day), ct), zone.Id);
    }

    /// <summary>What each Person's requests have cost this month, for the People who asked for anything.</summary>
    public static Task<Dictionary<Guid, CostView>> ThisMonthByPersonAsync(LapillosDb db, DateTime now, CancellationToken ct)
    {
        var month = MonthOf(now);
        return ByPersonAsync(db.ModelCalls.Where(c => c.At >= month), ct);
    }

    /// <summary>The start of the calendar month, in UTC, as providers bill.</summary>
    private static DateTime MonthOf(DateTime now) => new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    private static async Task<Dictionary<Guid, CostView>> ByPersonAsync(IQueryable<ModelCall> calls, CancellationToken ct) =>
        (await calls.Where(c => c.PersonId != null).GroupBy(c => c.PersonId!.Value).Select(g => new
        {
            Id = g.Key,
            Totals = new Totals(
                g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)),
        }).ToListAsync(ct)).ToDictionary(p => p.Id, p => p.Totals.ToView());

    private static async Task<Dictionary<Guid, CostView>> ByJourneyAsync(IQueryable<ModelCall> calls, CancellationToken ct) =>
        (await calls.Where(c => c.JourneyId != null).GroupBy(c => c.JourneyId!.Value).Select(g => new
        {
            Id = g.Key,
            Totals = new Totals(
                g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)),
        }).ToListAsync(ct)).ToDictionary(j => j.Id, j => j.Totals.ToView());

    private sealed record Totals(decimal Cost, long InputTokens, long OutputTokens, int Calls, int Unpriced)
    {
        public CostView ToView() => new(Cost, InputTokens, OutputTokens, Calls, Unpriced);
    }

    private static async Task<CostView> TotalAsync(IQueryable<ModelCall> calls, CancellationToken ct) =>
        (await calls.GroupBy(_ => 1).Select(g => new Totals(
            g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)))
            .SingleOrDefaultAsync(ct))?.ToView() ?? new(0, 0, 0, 0, 0);

    private static async Task<IReadOnlyList<KindCostView>> ByKindAsync(IQueryable<ModelCall> calls, CancellationToken ct) =>
        [.. (await calls.GroupBy(c => c.Kind).Select(g => new
            {
                g.Key,
                Totals = new Totals(
                    g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)),
            }).ToListAsync(ct))
            .OrderByDescending(k => k.Totals.Cost).ThenByDescending(k => k.Totals.Calls).ThenBy(k => k.Key?.ToString(), StringComparer.Ordinal)
            .Select(k => new KindCostView(k.Key, k.Totals.ToView()))];

    private static async Task<IReadOnlyList<ModelCostView>> ByModelAsync(IQueryable<ModelCall> calls, CancellationToken ct) =>
        [.. (await calls.GroupBy(c => new { c.Provider, c.Model }).Select(g => new
            {
                g.Key,
                Totals = new Totals(
                    g.Sum(c => c.Cost ?? 0), g.Sum(c => c.InputTokens), g.Sum(c => c.OutputTokens), g.Count(), g.Count(c => c.Cost == null)),
            }).ToListAsync(ct))
            .OrderBy(m => m.Key.Provider).ThenBy(m => m.Key.Model)
            .Select(m => new ModelCostView(m.Key.Provider, m.Key.Model, m.Totals.ToView()))];
}
