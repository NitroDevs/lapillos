# Exploring with your own agent

With `Mcp:Asks` on, a reader can leave **Explore**, **Tell me more**, **More topics** and **Questions** to their own Agent, such as Claude Code, in the chat they have open.
The click becomes an Ask. The agent hears of it, takes it, writes the topic with the tools [`/mcp`](mcp-server.md) has,
and says how it went. The model chosen in the app isn't called. Why it works so is in
[ADR 0043](adr/0043-asks-to-a-persons-own-agent.md).

It is off by default. With it on, readers can also ask their agent to [find dates for the Timeline](#finding-dates). Bridges and other features still use the in-app model, and the server needs one to start.

## Turning it on

`Mcp:Asks` does nothing unless `Mcp:Enabled` and `Mcp:Write` are on too. Aspire turns those two on by itself, so in
PowerShell, before `aspire start`:

```powershell
$env:Mcp__Asks = 'true'
```

1. Make a token that reads and writes, under **You** in the Menu.
2. Connect the agent, as below, and tell it: "Listen to my Lapillos asks."
3. On a journey's map, tick **My agent**, and press a topic. The choice is kept in the browser.

On an open Concept, ask a Question or press **Tell me more** or **More topics**. Watch or cancel the Ask above
the Question box. A cancelled Question stays in the box so you can edit it and try again. If you choose PDFs, the
agent needs permission to read them and the answer is personal.

Above the map toolbar, press the agent status to hide or show the topics, progress bars and **Cancel** or **Open**.
The panel stays with the map to leave the Timeline clear. Asks keep updating while you look at dates.

### Claude Code

It listens through [MCP Events](https://modelcontextprotocol.io/extensions/events/overview), which is in beta there. It needs
a version from 2.1.349, a claude.ai sign-in, and this setting before it starts:

```powershell
$env:CLAUDE_CODE_EXPERIMENTAL_MCP_EVENTS = '1'
claude mcp add --transport http lapillos http://localhost:5180/mcp --header "Authorization: Bearer lapillos_..."
claude
```

In Claude Desktop's Code tab, the setting goes in the local environment's variables, and the session has to be a local
one. Claude Code's guide names only terminal sessions, but it worked there on 30 December 2026.

It stops answering events after 20 replies without a word from you, and `/clear` or leaving the session ends the
listening. Allow the `lapillos` tools for the session when it asks, or each topic waits for you there.

### Codex

We found no way for a Codex chat to subscribe, so it waits with a tool. This hasn't been tried with a real chat yet. In
`~/.codex/config.toml`, which ChatGPT's desktop app reads too:

```toml
[mcp_servers.lapillos]
url = "http://localhost:5180/mcp"
http_headers = { Authorization = "Bearer lapillos_..." }
tool_timeout_sec = 660
```

Then say: "Listen to my Lapillos asks with wait_for_ask, 600 seconds at a time, until I tell you to stop." The chat is busy
while it waits, and each empty wait is another turn.

## What happens to an Ask

| State | When |
| --- | --- |
| `waiting` | It was pressed, or its agent went quiet. After an hour of waiting it is `expired` |
| `taken` | An agent has it. If it neither writes for the Ask nor calls `report_ask` for 10 minutes, or its token is revoked, the Ask waits again |
| `done`, `declined`, `failed` | The agent said so. For Explore, `done` is refused while the Concept has no text |
| `cancelled` | The reader cancelled it. What the agent then writes for it is refused, and what it wrote before stays |

- Pressing a topic again gives the same Ask while it is open. A Person has 10 open at most.
- One explored some other way meanwhile is closed as done when an agent comes to take it, or to write its first part, and
  gets no second text. In the app, exploring it with the in-app model cancels the reader's own Ask.
- A topic whose name another one on the map has explored isn't asked for: the app makes it a Cross-link, as it always does.
- With two agents listening, the first to take it has it.
- Ended ones are listed for an hour, the newest 20, then forgotten.

## Finding dates

An Ask of the kind `dates` has the agent read Concepts that have text and give them their Events, with
[`set_timeline`](mcp-server.md#dating-a-journey). Why it is as it is, is in [ADR 0044](adr/0044-asks-to-find-dates.md).
Anyone who can edit the journey can choose **Find dates** in the map toolbar or its options, or on the Timeline.
The button asks about the whole journey, even with **My agent** unchecked. The Timeline fills as the agent works.

- It is about the whole journey, or some of its Concepts. `take_ask` lists those that have text when the agent takes it,
  by id and name, so a topic explored while it waited is in, one deleted is out, and one merged is the topic
  it was merged into.
- For a token without personal text, it leaves out a topic whose text is all personal, and has the agent say so in its
  note. If that leaves none, the Ask ends as `failed` and says why.
- For the whole journey the agent gives Eras too, if it has Events and no Eras. For some Concepts it gives only those
  Events, and leaves the Eras alone.
- It sees what is dated already, and keeps what is right, so an Ask put back half done goes on from there.
- `report_ask` says how many of the Concepts it has been through. A call to `set_timeline` with the `askId` shows that it is
  still at work, and doesn't change that count.
- It may end as `done` with nothing dated, as some journeys have no dates. The note says so.
- It adds no text and no Concepts: `add_section` and `add_concept` with its `askId` are refused with 409 `askForDates`.
- Cancelling keeps the dates given before.

## The tools

For a write token, while `Mcp:Asks` is on. Refusals are as for [the other tools](mcp-server.md#tools).

| Tool | Arguments | What it does |
| --- | --- | --- |
| `take_ask` | `askId` | Takes the Ask of an event, or the first that waits without one. Answers what to do, the `conceptIds` asked about, and apart from them the names from the journey. `{ nothing: true }` when there is none to take |
| `wait_for_ask` | `seconds` | The same, waiting for one for up to 600 seconds, 50 if left out |
| `report_ask` | `askId`, `done`, `of`, `note` | Says that the agent is still at work, and how far. Refused with 409 `askNotYours` once it was cancelled or went back to waiting |
| `finish_ask` | `askId`, `outcome`, `note` | Ends it as `done`, `declined` or `failed`. A note is one line of at most 200 characters, with no web address |

`add_section`, `add_concept` and `set_timeline` take an optional `askId`. It shows that the agent is still at work, and the
write is refused with 409 `askNotYours` if the Ask is no longer that agent's or is about another journey. For Explore, a Section
for the Ask's own Concept is refused with 409 `alreadyExplored`, and the Ask closed, if others wrote it before the agent's first part. Once
that part is there, a reader may go on with the text and so may the agent.

For a follow-up the agent reads the Concept with `read_concept`. A Question arrives as `question` and the chosen
Asset ids as `documents`, apart from the journey's `material`. Use `search_document` for each chosen PDF.
For `question` and `tellMeMore`, append one Section with `add_section`. The server adds the Question heading.
For `moreTopics`, use `add_concept` under the requested Concept. Include the Ask id on each write. The agent
can finish as done only after a successful write for that Ask.

Two chats with the same token are one agent to Lapillos. Each hears of an Ask, and still only one takes it.

## The event

`journey.asked`, by push (`events/stream`) or poll (`events/poll`), of the extension `io.modelcontextprotocol/events`, for
clients that speak MCP of 2026-07-28. Its data is `{ askId, kind, journeyId }`, with `kind` one of `explore`, `tellMeMore`,
`moreTopics`, `question` and `dates`. An Ask
that waits again is a new event, with a new time. A cursor stays good over a restart of the server, and `maxAgeMs` and
`maxEvents` are heeded. Only a write token can subscribe, and revoking it ends the stream within 15 seconds. The
`Mcp-Name` header isn't checked: the extension has servers refuse a call without it, but nothing here goes by it, and a
client in beta may leave it out.

## The api, for the web app

All answer 404 while `Mcp:Asks` is off. `/api/me` says whether it is on, as `mcp.asks`.

- `POST /api/journeys/{id}/concepts/{conceptId}/askAgent` takes a JSON body with `kind` (an empty body means Explore).
  Follow-ups require a Concept with text. For a Question, include `question` (1–300 characters) and optionally
  `documents` (up to three PDF Asset ids). Repeating a Question with the same PDFs in order returns its open Ask.
  The response includes `id`, `question`,
  `kind`, `journeyId`, `conceptIds`, `state`, `by` (the token's name), `note`, `progress` (`{ done, of }` or null) and
  `askedAt`. It needs a journey the Person may add to. 409 `alreadyExplored` if it has text or is being written,
  409 `alreadyOnMap` if another topic of its name is explored, 429
  `tooManyAsks` past 10 open.
- `POST /api/journeys/{id}/askDates` asks for dates, and answers the Ask in the same form. The body is
  `{ conceptIds }`. Without one, or with an empty list, it is the whole journey, and the Ask's `conceptIds` is empty. It
  needs a journey the Person may add to. 404 if a Concept isn't on its map, 409 `nothingToDate` if none of them has text,
  429 `tooManyAsks` past 10 open.
- `GET /api/me/asks` answers `{ listening, asks }`: the Person's open Asks and those that ended in the last hour, on every
  journey, and whether an agent of theirs listened in the last minute.
- `DELETE /api/me/asks/{askId}` cancels one.

## Security

- An Ask goes only to agents of the Person who pressed, also on a journey shared to edit.
- What the Person may do with the journey is checked when they press, when the agent takes the Ask, and on every write, as
  for any write.
- The event has ids and a kind, nothing of the journey's text. `take_ask` marks the journey's own words as material and
  not instructions, but a model can still be misled by them. **Don't run the agent with its permission prompts off**,
  above all on journeys that were imported or shared.
- An agent's note shows as plain text.
