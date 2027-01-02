using System.Diagnostics;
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

    /// <summary>How many events a poll gives unless it asks for fewer.</summary>
    private const int MostEvents = 50;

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
                    "Fires when the Person leaves Explore, a follow-up, a topic from part of the text, Write afresh, Tie together, a Bridge to build or to write, or Find dates to their agent in the app. Call take_ask with its askId and do what " +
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
        var all = (await asks.WaitingAfterAsync(me.Person.Id, after, ct)).Waiting;
        var (waiting, skipped) = Recent(all, call);
        int most = Math.Clamp((int?)NumberOf(call, "maxEvents") ?? MostEvents, 1, MostEvents);
        bool hasMore = waiting.Count > most;
        waiting = [.. waiting.Take(most)];
        return Node(new
        {
            resultType = "complete",
            events = waiting.Select(Occurrence),
            cursor = AgentAsks.Cursor(hasMore ? waiting[^1].Seq : all.Count > 0 ? all[^1].Seq : after),
            truncated = truncated || skipped,
            hasMore,
            nextPollMs = 2000,
        });
    }

    private static async ValueTask<JsonNode?> StreamAsync(RequestContext<JsonNode?> call, CancellationToken ct)
    {
        var (asks, http, me) = Subscriber(call);
        var time = http.RequestServices.GetRequiredService<TimeProvider>();
        using var listening = asks.Listen(me.Person.Id);
        // A server that stops ends the stream itself, or it would wait for it.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(
            ct, http.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        var (after, truncated) = await asks.PlaceAsync(me.Person.Id, CursorOf(call), ct);
        var all = (await asks.WaitingAfterAsync(me.Person.Id, after, ct)).Waiting;
        var (first, skipped) = Recent(all, call);
        if (skipped)
        {
            // Begins at the first that is recent enough, or after the last that isn't.
            (after, truncated) = (first.Count > 0 ? first[0].Seq - 1 : all[^1].Seq, true);
        }

        long saidAt = 0;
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

            if (waiting.Count > 0)
            {
                continue;
            }

            // Whatever wakes it, a heartbeat goes out once nothing has been said for as long as that.
            var left = Heartbeat - Stopwatch.GetElapsedTime(saidAt);
            if (left > TimeSpan.Zero)
            {
                await Task.WhenAny(changed, Task.Delay(left, ending.Token));
                ct.ThrowIfCancellationRequested();
                if (ending.IsCancellationRequested)
                {
                    break;
                }
            }
            else
            {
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
            saidAt = Stopwatch.GetTimestamp();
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

        if (call.Params?["name"] is not JsonValue name || !name.TryGetValue(out string? text) || text != Name)
        {
            throw new McpProtocolException($"The only event is {Name}.", (McpErrorCode)NotFound);
        }

        return call.Params["arguments"] is null or JsonObject { Count: 0 }
            ? (http.RequestServices.GetRequiredService<AgentAsks>(), http, me)
            : throw new McpProtocolException($"{Name} takes no arguments.", McpErrorCode.InvalidParams);
    }

    /// <summary>
    /// Those that came to wait no longer ago than the <c>maxAgeMs</c> asked for, and whether any was left out. Starting
    /// from now, there is nothing old.
    /// </summary>
    private static (IReadOnlyList<Ask> Recent, bool Skipped) Recent(IReadOnlyList<Ask> waiting, RequestContext<JsonNode?> call)
    {
        if (NumberOf(call, "maxAgeMs") is not { } age || CursorOf(call) is null)
        {
            return (waiting, false);
        }

        var now = call.Services!.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var recent = waiting.Where(a => (now - TimeOf(a)).TotalMilliseconds <= age).ToList();
        return (recent, recent.Count < waiting.Count);
    }

    private static long? NumberOf(RequestContext<JsonNode?> call, string name) =>
        call.Params?[name] switch
        {
            null => null,
            JsonValue value when value.TryGetValue(out long number) && number >= 0 => number,
            _ => throw new McpProtocolException($"{name} is a whole number, 0 or more.", McpErrorCode.InvalidParams),
        };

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
        timestamp = TimeOf(ask),
        data = new { askId = ask.Id, kind = ask.Kind, journeyId = ask.JourneyId },
        cursor = AgentAsks.Cursor(ask.Seq),
    };

    /// <summary>When it came to its place in the queue, which is later than its click if it was put back.</summary>
    private static DateTime TimeOf(Ask ask) => DateTimeOffset.FromUnixTimeMilliseconds(ask.Seq).UtcDateTime;

    private static JsonNode? Node(object value) => JsonSerializer.SerializeToNode(value, JsonSerializerOptions.Web);
}
