# Asks to a Person's own agent

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was.

Accepted, 30 December 2026. It is step 1 of [issue 241](https://github.com/NitroDevs/lapillos/issues/241): Explore.
[Exploring with your own agent](../explore-with-your-own-agent.md) describes it as built.

Someone may already have an Agent open, such as Claude Code, that can reach more than the in-app model: their files, their
tools, any data they allow it. It could write journeys through `/mcp`, but only when told about each Concept in its own
chat. A click in the app should reach the chat that is open.

## Decided

- **A queue of Asks, whichever way the agent hears of them.** The Person's click makes an Ask. An Agent of theirs takes
  it, writes with the tools it had already, and says how it went. The app follows the Ask, not the agent.
- **Agents hear through [MCP Events](https://modelcontextprotocol.io/extensions/events/overview) first.** The agent's app
  does the listening, so waiting uses no model turns. Claude Code has it in beta. A click was tried with a small server
  outside Lapillos, on 30 December 2026, and woke an open chat in its terminal and in Claude Desktop's Code tab.
- **A tool that waits, `wait_for_ask`, on the same queue,** for agents that can't subscribe, such as Codex on the same
  computer. The chat is busy while it waits, and each empty wait is a model turn.
- **The event names the Ask, its kind and the journey, and nothing else.** What it says may reach a model unasked, and a
  journey's text can come from an import or another reader. `take_ask` gives the names, kept apart from what to do and
  marked as material. The Concepts are left out too, so that an Ask about many of them fits the same event.
- **An Ask has a kind and a list of Concepts,** though Explore is the only kind and has one. An empty list would be the
  whole journey. The next kinds, such as finding dates for the Timeline, then need no new table. An Era would be kept by
  its name and dates, as `set_timeline` replaces a journey's Eras and their ids with them.
- **The first agent to take an Ask has it, until it goes quiet for 10 minutes.** A write that names the Ask, or
  `report_ask`, shows that it is still at work. Any other call doesn't: two chats may share a token, and one at work
  would keep what the other dropped.
- **Only a waiting Ask runs out, after an hour,** so that a new chat doesn't start on old clicks. One that goes back to
  waiting starts its hour over, or it would run out at once.
- **Pressing twice gives the same Ask** while one of the same kind, about exactly the same Concepts, is open. Asks that
  only overlap are apart.
- **Cancelling refuses what the agent then writes for the Ask,** and keeps what it wrote before. The Ask's id is optional
  on `add_section` and `add_concept`: it ties a write to the Ask, and is no limit on what a write token may do.
- **Kept in the database,** so that a restart loses no click. Each ended Ask is forgotten after an hour, as the text it led
  to says who wrote it. Its place in the queue is the time in milliseconds, or one more than the last, as a count would
  start over once the rows are forgotten, and a listening agent would miss what came next.
- **Off unless `Mcp:Asks` is on,** which needs `Mcp:Write`. The reader then chooses in each browser whether Explore goes
  to the model chosen in the app or to their agent.

## Considered

- **Letting the model poll.** Every look would be a model turn, spent mostly on nothing. With Events the agent's app
  polls or listens instead, and the server offers both.
- **Lapillos starting the agent itself,** with an Agent SDK or a command line. It would be another session, not the chat
  that is open, and other apps may not run on people's Claude plans.
- **Links that open the agent's app with the words typed in.** They always start a new chat, and the Person presses Enter.
- **Waiting for the C# SDK to have Events.** It lets methods be registered by hand, which its version 2.5.0 marks as
  experimental. When it has Events, `AgentEvents` can use them.
- **Webhooks, for ChatGPT's chats in the cloud.** They need a public address, a check on the addresses the server is
  asked to call, and probably OAuth for `/mcp`. Later, on the same queue.

## Consequences

- The database is version 46, with the table `Asks`. Journey files don't have them.
- The server still doesn't start without an in-app model, and every other request still goes to it. The issue's later
  steps change that.
- Only one server uses the database (ADR 0001), so the queue takes one change at a time in memory, and wakes who listens
  there too.

## Follow-ups on a Concept (version 47)

The same choice covers Tell me more, More topics and Questions. A Question's words and ordered PDF choices
distinguish it from another on the same Concept. The event still carries only ids and a kind. The agent gets
the reader's words separately from journey material when it takes the Ask. A selected PDF requires a token that
can read it, and the answer stays personal just as it does for the in-app model.

An existing Section cannot prove that a follow-up was answered. Record the first successful write with the Ask
in the same transaction. A retry can add further Related Topics but cannot append a second answer to a Question
or Tell me more. If the agent goes quiet after writing, the next attempt to take the Ask closes it as done.
