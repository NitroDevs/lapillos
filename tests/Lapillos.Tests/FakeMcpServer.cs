using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lapillos.Tests;

/// <summary>
/// An MCP server over Streamable HTTP, in memory: it answers the handshake, and each tool call with what the test set.
/// It records every request, so that a test can see what reached it.
/// </summary>
public sealed class FakeMcpServer : HttpMessageHandler
{
    /// <summary>What a tool call gets back, as the JSON-RPC result: by default one text block.</summary>
    public Func<string, JsonObject, JsonNode> Tool { get; set; } = (_, _) => Text("Nothing.");

    /// <summary>Answer as a stream of server-sent events instead of plain JSON.</summary>
    public bool AsEvents { get; set; }

    /// <summary>When set, every request gets this instead.</summary>
    public HttpResponseMessage? Instead { get; set; }

    public List<(HttpMethod Method, Uri Uri, string? Method2, JsonObject? Body)> Requests { get; } = [];

    public List<(string Name, JsonObject Arguments)> Calls { get; } = [];

    /// <summary>The Authorization header of each request, or nothing where it had none.</summary>
    public List<string?> Authorizations { get; } = [];

    public static JsonNode Text(params string[] blocks) => new JsonObject
    {
        ["content"] = new JsonArray([.. blocks.Select(b => (JsonNode)new JsonObject { ["type"] = "text", ["text"] = b })]),
        ["isError"] = false,
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct)) as JsonObject;
        string? method = body?["method"]?.GetValue<string>();
        Requests.Add((request.Method, request.RequestUri!, method, body));
        Authorizations.Add(request.Headers.Authorization?.ToString());
        if (Instead is { } instead)
        {
            return instead;
        }

        if (request.Method == HttpMethod.Delete)
        {
            return new(HttpStatusCode.OK);
        }

        if (request.Method != HttpMethod.Post)
        {
            return new(HttpStatusCode.MethodNotAllowed);
        }

        if (body?["id"] is null)
        {
            return new(HttpStatusCode.Accepted);
        }

        JsonNode result;
        switch (method)
        {
            case "initialize":
                result = new JsonObject
                {
                    ["protocolVersion"] = body["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "fake", ["version"] = "1" },
                };
                break;
            case "tools/call":
                string name = body["params"]!["name"]!.GetValue<string>();
                var arguments = body["params"]!["arguments"] as JsonObject ?? [];
                Calls.Add((name, arguments));
                result = Tool(name, arguments);
                break;
            default:
                return Json(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = body["id"]!.DeepClone(),
                    ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" },
                });
        }

        var response = Json(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = body["id"]!.DeepClone(), ["result"] = result });
        if (method == "initialize")
        {
            response.Headers.Add("Mcp-Session-Id", "session-1");
        }

        return response;
    }

    private HttpResponseMessage Json(JsonObject message)
    {
        string json = message.ToJsonString();
        return new(HttpStatusCode.OK)
        {
            Content = AsEvents
                ? new StringContent($"event: message\ndata: {json}\n\n", Encoding.UTF8, "text/event-stream")
                : new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>The answers of Kentico's search as JSON text, as the scripted Source gives them.</summary>
    public static JsonNode Results(params object[] results) => Text(JsonSerializer.Serialize(new { results }));
}
