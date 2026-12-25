using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Lapillos;

/// <summary>What a free service asks of those who read it, kept to by <see cref="OpenDataHttp"/>.</summary>
/// <param name="Name">What the logs call it.</param>
/// <param name="Base">Its address, ending in a slash. No other host is ever asked.</param>
/// <param name="AtOnce">How many requests are under way at once, at most.</param>
/// <param name="Most">How many requests are made in any stretch of <paramref name="Per"/>, at most.</param>
/// <param name="MaxAnswer">The most bytes one answer may hold.</param>
public sealed record OpenDataLimits(string Name, Uri Base, int AtOnce, int Most, TimeSpan Per, int MaxAnswer);

/// <summary>
/// Reads JSON from one free, public service within what it asks: it says who is asking, keeps to so many requests at
/// once and in a while, and after being told to slow down asks nothing more until the time it was given has passed. No
/// redirect is followed. A request that would go over a limit fails at once, as a reader is waiting for the text.
/// </summary>
public sealed class OpenDataHttp : IDisposable
{
    /// <summary>How long to leave a service alone that says to slow down without saying for how long, as Wikimedia asks.</summary>
    public static readonly TimeSpan ShortestRest = TimeSpan.FromSeconds(5);
    /// <summary>The longest a service is left alone on its word, so that a wrong date doesn't switch it off for good.</summary>
    public static readonly TimeSpan LongestRest = TimeSpan.FromHours(1);

    private readonly OpenDataLimits limits;
    private readonly TimeProvider time;
    private readonly HttpClient http;
    private readonly SemaphoreSlim turns;
    private readonly Queue<DateTimeOffset> made = new();
    private readonly Lock _lock = new();
    private DateTimeOffset restingUntil = DateTimeOffset.MinValue;

    /// <param name="contact">A web page or address where whoever runs this app can be reached, as Wikimedia asks for.</param>
    public OpenDataHttp(OpenDataLimits limits, string contact, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        this.limits = limits;
        this.time = time ?? TimeProvider.System;
        turns = new(limits.AtOnce);
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        })
        {
            BaseAddress = limits.Base,
            Timeout = TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Lapillos/0.1 (+{contact})");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>The JSON at a path of the service, or nothing when it says there is none (404).</summary>
    /// <exception cref="HttpRequestException">
    /// It couldn't be reached, answered with an error, a redirect or something that isn't JSON, or is asked too much, with
    /// <see cref="HttpStatusCode.TooManyRequests"/>.
    /// </exception>
    public async Task<JsonDocument?> JsonAsync(string path, CancellationToken ct)
    {
        await turns.WaitAsync(ct);
        try
        {
            using var response = await SendAsync(path, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"{limits.Name} answered {(int)response.StatusCode}.", null, response.StatusCode);
            }

            return await ReadAsync(response, ct);
        }
        finally
        {
            turns.Release();
        }
    }

    /// <summary>
    /// Where a path of the service leads, for one that answers with a redirect, or nothing when it says there is none (404).
    /// The address is only given back: it is never followed.
    /// </summary>
    /// <exception cref="HttpRequestException">As <see cref="JsonAsync"/>, or it answered with anything but a redirect.</exception>
    public async Task<Uri?> RedirectAsync(string path, CancellationToken ct)
    {
        await turns.WaitAsync(ct);
        try
        {
            using var response = await SendAsync(path, ct);
            return response.StatusCode == HttpStatusCode.NotFound ? null
                : (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location ? new Uri(limits.Base, location)
                : throw new HttpRequestException(
                    $"{limits.Name} answered {(int)response.StatusCode} where a redirect was expected.", null, response.StatusCode);
        }
        finally
        {
            turns.Release();
        }
    }

    public void Dispose()
    {
        http.Dispose();
        turns.Dispose();
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken ct)
    {
        TakeTurn();
        var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            var rest = Rest(response.Headers.RetryAfter);
            response.Dispose();
            throw new HttpRequestException(
                $"{limits.Name} asked the app to slow down, so it isn't asked again for {rest.TotalSeconds:0} seconds.", null,
                HttpStatusCode.TooManyRequests);
        }

        return response;
    }

    /// <summary>Counts a request, or refuses it when the service is being left alone or was asked enough lately.</summary>
    private void TakeTurn()
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            while (made.TryPeek(out var oldest) && now - oldest >= limits.Per)
            {
                made.Dequeue();
            }

            if (now < restingUntil || made.Count >= limits.Most)
            {
                throw new HttpRequestException(
                    now < restingUntil
                        ? $"{limits.Name} asked the app to slow down, and that time isn't over."
                        : $"{limits.Name} was asked {limits.Most} times in the last {limits.Per.TotalSeconds:0} seconds, as many as Lapillos allows itself.",
                    null, HttpStatusCode.TooManyRequests);
            }

            made.Enqueue(now);
        }
    }

    private TimeSpan Rest(RetryConditionHeaderValue? retryAfter)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            var asked = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - now : ShortestRest);
            var rest = asked < ShortestRest ? ShortestRest : asked > LongestRest ? LongestRest : asked;
            restingUntil = restingUntil > now + rest ? restingUntil : now + rest;
            return rest;
        }
    }

    private async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limits.MaxAnswer)
        {
            throw TooLarge();
        }

        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var held = new MemoryStream();
        byte[] buffer = new byte[81_920];
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (held.Length + read > limits.MaxAnswer)
            {
                throw TooLarge();
            }

            await held.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        held.Position = 0;
        try
        {
            return await JsonDocument.ParseAsync(held, cancellationToken: ct);
        }
        catch (JsonException)
        {
            throw new HttpRequestException($"{limits.Name}'s answer wasn't JSON.");
        }

        HttpRequestException TooLarge() => new($"{limits.Name}'s answer was too large to read.");
    }
}

/// <summary>Reads JSON a service sent, which may hold anything, without ever throwing for what is missing or of another kind.</summary>
internal static class LooseJson
{
    public static JsonElement? Get(this JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    public static IEnumerable<JsonElement?> Items(this JsonElement? list) =>
        list is { ValueKind: JsonValueKind.Array } l ? l.EnumerateArray().Select(e => (JsonElement?)e) : [];

    public static IEnumerable<(string Name, JsonElement? Value)> Fields(this JsonElement? parent) =>
        parent is { ValueKind: JsonValueKind.Object } p ? p.EnumerateObject().Select(f => (f.Name, (JsonElement?)f.Value)) : [];

    public static string? Text(this JsonElement? value) => value is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    public static long? Number(this JsonElement? value) =>
        value is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long number) ? number : null;
}
