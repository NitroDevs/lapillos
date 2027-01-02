# Exploring with your own agent

With `Mcp:Asks` on, a reader can leave **Explore** and what else they ask of a topic to their own Agent, such as Claude Code, in the chat they have open:
**Tell me more**, **More topics**, **Questions**, a topic from part of the text, **Write afresh**, a Section on the new links after a merge, a new [Bridge](#building-a-bridge), and [Write the bridge](#writing-a-bridge).
The click becomes an Ask. The agent hears of it, takes it, writes the topic with the tools [`/mcp`](mcp-server.md) has,
and says how it went. The model chosen in the app isn't called. Why it works so is in
[ADR 0043](adr/0043-asks-to-a-persons-own-agent.md), [ADR 0046](adr/0046-asks-about-a-topics-text.md) and
[ADR 0048](adr/0048-agents-build-bridges-when-asked.md).

It is off by default. With it on, readers can also leave it to their agent to [find dates for the Timeline](#finding-dates). Chats and other features still use the in-app model, and the server needs one to start.

## Turning it on

`Mcp:Asks` does nothing unless `Mcp:Enabled` and `Mcp:Write` are on too. Aspire turns those two on by itself, so in
PowerShell, before `aspire start`:

```powershell
$env:Mcp__Asks = 'true'
```

1. Make a token that reads and writes, under **You** in the Menu.
2. Connect the agent, as below, and tell it: "Listen to my Lapillos asks."
3. On a journey's map, tick **My agent**, and press a topic.

**My agent** is one choice for every journey, kept in the browser. It isn't set for each journey, or kept with the Person, so
another browser or device has its own, and starts with it unticked. Unticked, the in-app model answers, also for **Find dates**.

On an open Concept, ask a Question or press **Tell me more** or **More topics**. Watch or cancel the Ask above
the Question box. A cancelled Question stays in the box so you can edit it and try again. If you choose PDFs, the
agent reads those of the journey to answer.

Select words and press **Explore**, or press **Explore this as its own topic** below a Section, and the agent names the topic
and writes it. **Open** then leads there. **Write afresh** in the card's menu, and **Add a Section** or **Write it all afresh** in
the window that merges two topics, go to the agent too. While a topic has an open Ask, the other buttons that would change
its text are off. One that was cancelled, declined or failed after a merge can be asked for again from the same line.

**Bridge it** and **Bridge them** in Build a bridge, and **Try another** and **Reach further** on a Bridge's bar, go to the
agent too, as does **Write the bridge** there. Each says how it goes where it was pressed, with **Cancel**. **Show** in the
agent's list leads to a Bridge it built or wrote.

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
| `done`, `declined`, `failed` | The agent said so. For Explore, `done` is refused while the Concept has no text, and for Write the bridge while any of its topics has none |
| `cancelled` | The reader cancelled it. What the agent then writes for it is refused, and what it wrote before stays |

- Pressing a topic again gives the same Ask while it is open. A Person has 10 open at most.
- One explored some other way meanwhile is closed as done when an agent comes to take it, or to write its first part, and
  gets no second text. In the app, exploring it with the in-app model cancels the reader's own Ask. An Ask to write a Bridge
  [goes on with the rest](#writing-a-bridge) in both cases.
- A topic whose name another one on the map has explored isn't asked for: the app makes it a Cross-link, as it always does.
- With two agents listening, the first to take it has it.
- Ended ones are listed for an hour, the newest 20, then forgotten.

## A topic from part of the text

Kinds `ownTopic`, for a Section, and `highlight`, for words in one. One Ask has the topic named and written:

1. `take_ask` gives `material.sectionId`, and for a highlight the words as `material.highlight`.
2. The agent reads the Concept and calls `add_concept` under it with the `askId`, once. The Section or the words lead to
   the new topic from then on, and it is the reader's own, marked "Yours". If a topic of that name is explored already, or is among
   the Concept's Related Topics, they lead there.
3. It writes the topic with `add_section`, and adds Related Topics under it, with the same `askId`. If the topic had its text
   already, there is nothing to write, and text given for it is refused with 409 `alreadyExplored`.

If the agent goes quiet after naming it, the topic stays, and the next `take_ask` asks only for its text. If the Section was
replaced before the topic was named, the Ask fails and says to choose the part again.

## Write afresh

Kind `refresh`. The agent reads the Concept and calls `rewrite_concept` once, with every Section, the `askId` and the `version`
it read. This is the only way an agent replaces text it didn't write.

- It gives one Section for each there is, in the same order. Each keeps its heading, or the reader's question, whatever the
  agent sends. After a merge, a part headed only by the merged topic's name takes the agent's heading.
- The earlier text becomes an earlier Version, which **Bring back** returns.
- A picture or media stays only if the new text cites what it is from.
- 409 `textChanged` if the text isn't of that version any more, or the number of Sections differs. Nothing is written.

## Tie together

Kind `tieTogether`, after a merge with **Add a Section**. `material.links` lists the links the merge gave the Concept, each as
a sentence: `from`, `label`, `to`, with the `conceptId` at the other end. The agent adds one Section on them. If none of them
is left when it takes the Ask, the Ask fails.

## Building a Bridge

Kind `bridge`, to a Loose topic or between two explored Concepts.

1. `take_ask` gives `material.bridge`: where it starts as `from`, unless that is left to the agent, the name it ends on as `to`,
   `leastHops` and `mostHops` for the reach, and `why`, where somebody said. Between two Concepts also `way`, how the map joins them
   now, and `others`, the topics other Bridges between them go through. To replace a Bridge, `replaces` has its topics.
2. The agent calls `add_bridge` once with every Hop. Lapillos checks it as it checks the in-app model's, and saves all of it
   or nothing. One that doesn't fit is refused with 409 `bridgeUnfit` and what to mend, and the agent may send another.
3. It finishes as `done`, or as `declined` when there is no good way. The reader sees why, and can reach further.

- A Bridge being replaced stays until the new one is saved, in one change. If it was explored meanwhile, it is kept and the Ask
  fails.
- If an end is gone, or the Loose topic was joined some other way, `add_bridge` is refused with 409 `bridgeImpossible` and
  the Ask is closed as failed. `take_ask` closes such an Ask too.
- The new topics have no text. Explore them one by one, or press [**Write the bridge**](#writing-a-bridge).
- In a journey that uses Wikipedia, the links between its articles are looked up for each Hop. Hops aren't checked against Sources, as that
  takes the in-app model.

## Writing a Bridge

Kind `writeBridge`, for a Bridge on the map, whoever built it. One Ask is for every topic on it that has no text.

1. `take_ask` gives `material.crossing`: where the Bridge starts as `from`, what it ends on as `to`, with `toConceptId` when that
   is a Concept explored already, and `why`, where somebody said. `stones` has the topics to write, in order, each with the
   Hop `into` it and `outOf` it as sentences, and as `beforeId` the Concept to read first.
2. The agent writes each with `add_section` and adds Related Topics under it with `add_concept`, with the `askId`. Text for a topic
   is refused with 409 `notYet` while one before it has none. Each shows in the app as it is written, and the Ask's progress
   counts them by itself.
3. It finishes as `done` once all of them have text, but for any whose name another explored topic has by then: the map
   can't hold both, so that one is refused with 409 `alreadyOnMap` and left.

- A topic explored some other way meanwhile is refused with 409 `alreadyExplored`, and one deleted with 404. The Ask stays open, and the agent goes on
  with the next.
- If the reader cancels, what was written stays, and **Write the bridge** asks for the rest. If the agent goes quiet, the
  Ask waits again, and the next agent is given the rest.
- If the whole Bridge is removed, the Ask fails when it is taken, written for or finished, with 409 `bridgeImpossible`.
- While an Ask to explore one of its topics is open, **Write the bridge** is refused with 409 `conceptBusy`, so that no
  topic is written twice.
- While it is open, **Explore** on one of its topics with **My agent** on gives the same Ask, and the in-app **Write the
  bridge** is refused for that reader.

## Finding dates

An Ask of the kind `dates` has the agent read Concepts that have text and give them their Events, with
[`set_timeline`](mcp-server.md#dating-a-journey). Why it is as it is, is in [ADR 0044](adr/0044-asks-to-find-dates.md).
With **My agent** ticked, anyone who can edit the journey can choose **Find dates** in the map toolbar or its options, or on the Timeline.
The button asks about the whole journey, and the Timeline fills as the agent works. Unticked, it is
[the in-app model](using-the-app.md#finding-dates) that answers, for the journey's owner only. It doesn't start while an
Ask for the journey's dates is open.

- **It reads only what is new.** `take_ask` lists the Concepts with text that nobody has read for dates yet, each with its
  `sectionIds`: topics explored since the last time, and Sections added by **Tell me more**. What the in-app model read
  counts too. With nothing new, no Ask is made, and the answer is 409 `datesUpToDate`. Where nothing was recorded, as for a topic
  dated before this was kept, text older than its newest Event counts as read
  ([ADR 0049](adr/0049-find-dates-reads-a-whole-journey.md)).
- That list is made when the agent takes the Ask, so a topic explored while it waited is in, one deleted is out, and one
  merged is the topic it was merged into. An Ask put back half done goes on from there.
- **It says what it read.** It names each Concept in `set_timeline` with `readSectionIds`, also one with no dates, so that
  nobody reads that text again. Text written after it read a topic stays new.
- **It only adds Events.** None is changed or removed, and one given again by its name is left out. To have your agent
  review, correct or remove dates, ask it in its own chat.
- **Eras:** for the whole journey the agent gives some if there are none and it has five Events or more. If there are, it looks at them again
  when Events were added or corrected since. The owner's agent may change any, and someone else's only those it gave
  for that Person. An Ask about some Concepts leaves them alone.
- `report_ask` says how many of the Concepts it has been through. A call to `set_timeline` with the `askId` shows that it is
  still at work, and doesn't change that count.
- It may end as `done` with nothing dated, as some journeys have no dates, once it said what it read. The note says so.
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
| `add_bridge` | `journeyId`, `askId`, `hops`, `from` | Builds the Bridge of a `bridge` Ask, whole, as [above](#building-a-bridge). Each of `hops` is `{ name, label, why }`, and `from` is only for when the Ask leaves the start open. Refused with 409 `wrongAsk` for any other Ask |
| `rewrite_concept` | `journeyId`, `conceptId`, `askId`, `version`, `sections`, `summary` | Replaces a Concept's whole text, for [Write afresh](#write-afresh) only. Refused with 409 `wrongAsk` for any other Ask |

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
`moreTopics`, `question`, `ownTopic`, `highlight`, `refresh`, `tieTogether`, `bridge`, `writeBridge` and `dates`. An Ask
that waits again is a new event, with a new time. A cursor stays good over a restart of the server, and `maxAgeMs` and
`maxEvents` are heeded. Only a write token can subscribe, and revoking it ends the stream within 15 seconds. The
`Mcp-Name` header isn't checked: the extension has servers refuse a call without it, but nothing here goes by it, and a
client in beta may leave it out.

## The api, for the web app

All answer 404 while `Mcp:Asks` is off. `/api/me` says whether it is on, as `mcp.asks`.

- `POST /api/journeys/{id}/concepts/{conceptId}/askAgent` takes a JSON body with `kind` (an empty body means Explore).
  Follow-ups require a Concept with text. For a Question, include `question` (1–300 characters) and optionally
  `documents` (up to three PDF Asset ids). Repeating a Question with the same PDFs in order returns its open Ask.
  `ownTopic` and `highlight` need `section`, its position, and `highlight` also the words as `highlight` and where they start
  as `start`. `tieTogether` needs `joined`, the ids of the Concepts a merge joined it to, which `refresh` may have too.
  The response includes `id`, `question`, `highlight`, `topicId` (the topic made of part of the text, once named),
  `kind`, `journeyId`, `conceptIds`, `state`, `by` (the token's name), `note`, `progress` (`{ done, of }` or null) and
  `askedAt`. It needs a journey the Person may add to. 409 `alreadyExplored` if it has text or is being written,
  409 `alreadyOnMap` if another topic of its name is explored, 409 `textChanged` if the
  Section is gone, 409 `alreadyTopic` if the part leads to a topic already, 409 `nothingToTie` if none of `joined` is joined to it, 429
  `tooManyAsks` past 10 open.
- `POST /api/journeys/{id}/askDates` asks for dates, and answers the Ask in the same form. The body is
  `{ conceptIds }`. Without one, or with an empty list, it is the whole journey, and the Ask's `conceptIds` is empty. It
  needs a journey the Person may add to. 404 if a Concept isn't on its map, 409 `nothingToDate` if none of them has text,
  429 `tooManyAsks` past 10 open.
- `POST /api/journeys/{id}/askBridge` asks for a Bridge, and answers the Ask in the same form, with `bridge` as
  `{ looseTopicId, reach, why, replacing, bridgeId }`, `bridgeId` once it is built. The body is `{ looseTopic, from, reach, replacing }`
  to a Loose topic, where `from` may be left out, or `{ from, to, reach, why, replacing }` between two Concepts. It is refused as
  [the in-app one](using-the-app.md#loose-topics-and-bridges) is, and with 409 `bridging` while another is open for the same
  place. 429 `tooManyAsks` past 10 open.
- `POST /api/journeys/{id}/bridges/{bridgeId}/askWrite` asks for a Bridge's topics to be written, with no body, and answers the Ask in
  the same form, its `conceptIds` the topics with no text and `bridge.bridgeId` the Bridge. Pressed again while it is open, it
  gives the same Ask. 404 for no such Bridge, 409 `nothingToWrite` if none is left to write, 409 `bridgeWriting` while the
  in-app model writes it, 409 `conceptBusy` while one of them is being written, 429 `tooManyAsks` past 10 open.
- `GET /api/me/asks` answers `{ listening, asks }`: the Person's open Asks and those that ended in the last hour, on every
  journey, and whether an agent of theirs listened in the last minute.
- `DELETE /api/me/asks/{askId}` cancels one.

## Security

- An Ask goes only to agents of the Person who pressed, also on a journey shared to edit.
- What the Person may do with the journey is checked when they press, when the agent takes the Ask, and on every write, as
  for any write.
- The event has ids and a kind, nothing of the journey's text. `take_ask` marks the journey's own words as material and
  not instructions, highlighted words too, but a model can still be misled by them. **Don't run the agent with its permission prompts off**,
  above all on journeys that were imported or shared.
- An agent's note shows as plain text.
