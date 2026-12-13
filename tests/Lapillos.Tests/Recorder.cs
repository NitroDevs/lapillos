using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>
/// Stands in for a provider's HTTP connection: records each request and answers it in turn from the answers given,
/// repeating the last. No key or network is needed.
/// </summary>
public class Recorder(params Func<HttpResponseMessage>[] answers) : HttpMessageHandler
{
    public record Request(string Method, string Uri, IReadOnlyDictionary<string, string> Headers, JsonNode? Body);

    public List<Request> Requests { get; } = [];

    public HttpClient Client() => new(this, disposeHandler: false);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Add(new(
            request.Method.Method,
            request.RequestUri!.ToString(),
            request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value)),
            body.Length == 0 ? null : JsonNode.Parse(body)));
        return answers[Math.Min(Requests.Count, answers.Length) - 1]();
    }

    public static Func<HttpResponseMessage> Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        () => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static Func<HttpResponseMessage> Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        Json(JsonSerializer.Serialize(body), status);

    /// <summary>Server-sent events, each given as its event name and its data, or its data alone.</summary>
    public static Func<HttpResponseMessage> Sse(params (string? Event, string Data)[] events) => () => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            string.Concat(events.Select(e => (e.Event is null ? "" : $"event: {e.Event}\n") + $"data: {e.Data}\n\n")),
            Encoding.UTF8, "text/event-stream"),
    };

    public static async Task<string> TextOf(ILanguageModel model)
    {
        var text = new StringBuilder();
        await foreach (string chunk in model.StreamTextAsync("rules", "input", CancellationToken.None))
        {
            text.Append(chunk);
        }

        return text.ToString();
    }
}
