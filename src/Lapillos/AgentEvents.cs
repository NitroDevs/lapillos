using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.EntityFrameworkCore;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Lapillos;

/// <summary>
/// MCP Events (the extension <c>io.modelcontextprotocol/events</c>, in beta) with one event, <see cref="Name"/>: the Person
/// asked for something in the app. The C# SDK doesn't have the extension, so its methods are registered by hand, by push
/// and by poll. They don't pass the tools' filters, so each checks the token itself. An event carries ids and nothing of
/// the journey's text.
/// </summary>
public static class AgentEvents
{
    public const string Name = "journey.asked";
    public const string Extension = "io.modelcontextprotocol/events";
    private const string SubscriptionId = "io.modelcontextprotocol/subscriptionId";

    /// <summary>The extension's own error codes.</summary>
    private const int NotFound = -32023, Forbidden = -32024;

    /// <summary>How often a stream with nothing to say says so, and how soon it ends once its token has gone.</summary>
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    public static void Add(McpServerOptions options)
    {
        options.ServerInstructions += AgentAskTools.Instructions;
        options.Capabilities ??= new();
        options.Capabilities.Extensions ??= new Dictionary<string, object>();
        options.Capabilities.Extensions[Extension] = new JsonObject();
#pragma warning disable MCPEXP002 // Registering a method by hand is marked experimental, and is the only way until the SDK has Events.
        options.RequestHandlers =
        [
            .. options.RequestHandlers ?? [],
            new() { Method = "events/list", Handler = (call, _) => ValueTask.FromResult(List(call)) },
            new() { Method = "events/poll", Handler = PollAsync },
            new() { Method = "events/stream", Handler = StreamAsync },
        ];
#pragma warning restore MCPEXP002
    }

    /// <summary>
    /// Whether the token a long call began with is still good: not revoked, not run out, and its Person not removed. The
    /// door only checks when a call begins.
    /// </summary>
    internal static Task<bool> HoldsAsync(HttpContext http, AgentCaller me, TimeProvider time, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var db = AgentTools.Db(http);
        return (from t in db.AgentTokens
                join p in db.People on t.PersonId equals p.Id
                where t.Id == me.TokenId && t.ExpiresAt > now && p.RemovedAt == null
                select t.Id).AnyAsync(ct);
    }

    private static JsonNode? List(RequestContext<JsonNode?> call) => Node(new
    {
        resultType = "complete",
        events = !McpServer.MayWrite(call.Services) ? [] : new[]
        {
            new
            {
                name = Name,
                title = "The Person asked for something in Lapillos",
                description =
                    "Fires when the Person presses Explore in the app and leaves it to their agent. Call take_ask with its askId and do what " +
                    "that says. Right after subscribing, call take_ask once without an id, for what was asked before.",
                delivery = new[] { "push", "poll" },
                inputSchema = new { type = "object", properties = new { }, additionalProperties = false },
                payloadSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        askId = new { type = "string" },
                        kind = new { type = "string" },
                        journeyId = new { type = "string" },
                    },
                    required = new[] { "askId", "kind", "journeyId" },
                },
            },
        },
    });

    private static async ValueTask<JsonNode?> PollAsync(RequestContext<JsonNode?> call, CancellationToken ct)
    {
        var (asks, _, me) = Subscriber(call);
        using var listening = asks.Listen(me.Person.Id);
        var (after, truncated) = await asks.PlaceAsync(me.Person.Id, CursorOf(call), ct);
        var (waiting, _) = await asks.WaitingAfterAsync(me.Person.Id, after, ct);
        return Node(new
        {
            resultType = "complete",
            events = waiting.Select(Occurrence),
            cursor = AgentAsks.Cursor(waiting.Count > 0 ? waiting[^1].Seq : after),
            truncated,
            hasMore = false,
            nextPollMs = 2000,
        });
    }

    private static async ValueTask<JsonNode?> StreamAsync(RequestContext<JsonNode?> call, CancellationToken ct)
    {
        var (asks, http, me) = Subscriber(call);
        var time = http.RequestServices.GetRequiredService<TimeProvider>();
        using var listening = asks.Listen(me.Person.Id);
        var (after, truncated) = await asks.PlaceAsync(me.Person.Id, CursorOf(call), ct);
        await SendAsync("active", new { cursor = AgentAsks.Cursor(after), truncated, heartbeatMs = (int)Heartbeat.TotalMilliseconds });
        while (true)
        {
            var (waiting, changed) = await asks.WaitingAfterAsync(me.Person.Id, after, ct);
            if (!await HoldsAsync(http, me, time, ct))
            {
                await SendAsync("terminated", new { error = new { code = Forbidden, message = "This token has run out or was revoked." } });
                break;
            }

            foreach (var ask in waiting)
            {
                await SendAsync("event", Occurrence(ask));
                after = ask.Seq;
            }

            if (waiting.Count == 0 && await Task.WhenAny(changed, Task.Delay(Heartbeat, ct)) != changed)
            {
                ct.ThrowIfCancellationRequested();
                await SendAsync("heartbeat", new { cursor = AgentAsks.Cursor(after) });
            }
        }

        return Node(new { resultType = "complete", _meta = Subscription() });

        Dictionary<string, RequestId> Subscription() => new() { [SubscriptionId] = call.JsonRpcRequest.Id };

        async Task SendAsync(string what, object value)
        {
            var fields = Node(value)!.AsObject();
            fields["_meta"] = Node(Subscription());
            await call.Server.SendMessageAsync(new JsonRpcNotification { Method = "notifications/events/" + what, Params = fields }, ct);
        }
    }

    /// <summary>Who polls or streams, once their token may answer asks and the event is one there is.</summary>
    private static (AgentAsks Asks, HttpContext Http, AgentCaller Me) Subscriber(RequestContext<JsonNode?> call)
    {
        var (http, me) = AgentTools.Caller(call.Services!.GetRequiredService<IHttpContextAccessor>());
        if (!McpServer.MayWrite(call.Services))
        {
            throw new McpProtocolException("Answering what the Person asks for needs a token that may write.", (McpErrorCode)Forbidden);
        }

        return call.Params?["name"] is JsonValue name && name.TryGetValue(out string? text) && text == Name
            ? (http.RequestServices.GetRequiredService<AgentAsks>(), http, me)
            : throw new McpProtocolException($"The only event is {Name}.", (McpErrorCode)NotFound);
    }

    private static string? CursorOf(RequestContext<JsonNode?> call) =>
        call.Params?["cursor"] switch
        {
            null => null,
            JsonValue value when value.TryGetValue(out string? cursor) => cursor,
            _ => throw new McpProtocolException("The cursor is one an earlier answer gave, or null.", McpErrorCode.InvalidParams),
        };

    /// <summary>
    /// The event's data has no Concept: what an ask covers may be a long list or a whole journey, and <c>take_ask</c> gives it.
    /// </summary>
    private static object Occurrence(Ask ask) => new
    {
        // An ask that waits again is news again.
        eventId = $"{ask.Id}.{ask.Seq}",
        name = Name,
        timestamp = ask.AskedAt,
        data = new { askId = ask.Id, kind = ask.Kind, journeyId = ask.JourneyId },
        cursor = AgentAsks.Cursor(ask.Seq),
    };

    private static JsonNode? Node(object value) => JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web);
}
