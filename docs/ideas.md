# Ideas not built yet

Plans and ideas for Lapillos that are not built, with what was found when they were looked into. Facts about other
services were checked in December 2026 and may have changed. An idea marked **Decided** has an agreed design; the rest
are starting points.

## Sources

### Retrieve evidence from an external vector index (later)

Wait until [generating complete Knowledge Journeys](#generate-a-complete-knowledge-journey) is finished.
Keep this as one backlog idea until then. The reader or institution sets up and populates its own index,
including extraction, chunking, embeddings and refreshes. Lapillos helps retrieve and cite the evidence.

An external Agent can already use its own retrieval tools alongside [Lapillos MCP](mcp-server.md).
Document how to search, check the original evidence and write Sections with supported Passages and Visibility.
Identify any gaps in citation support. Later, let the in-app model use the same evidence through an optional
server integration, including on hosted Lapillos. Start with Qdrant and one hosted query embedding model
compatible with the collection. An optional Aspire container could support development. Leave local embedding
providers for later. Ordinary use needs no vector service.

The index helps find evidence. Cite the original Source and keep stable locators such as paper and page,
media and timestamp, or repository, commit and lines. A saved journey should remain readable with the index
offline or replaced. Respect Source access before sending evidence to a model. Check proposed relationships
against the material itself. This leaves [Concept search](adr/0009-search-by-other-names-before-embeddings.md) alone.

Try large paper collections, then retrieval across images, video and text, and across repositories, API contracts,
documentation and infrastructure. Separately, an Agent or a dedicated Source could use Roslyn to trace .NET
symbols and calls without embeddings. Living journeys that suggest updates when evidence changes are further off.

### More from films and TV

Films and TV as a Source is built ([Sources](sources.md#films-and-tv)). Left from the plan:

- **Starting from a film, show or person** is built on the server
  ([ADR 0038](adr/0038-journeys-start-from-a-film-found-by-search.md)). The search on the start page is
  [#189](https://github.com/NitroDevs/lapillos/issues/189). Left out of it: a film as the start of a planned journey, and
  showing on the card what a topic is tied to.
- **A film in your Plex library is the same film here**: both know its IMDb id, so a Concept tied to a Plex item could be
  written from its open data too, and a passage here could offer **Open in Plex** to those who may.
- **A show's episodes**, from TVmaze, for a Concept that is one episode.
- **Better picks for a genre**: they are ordered by how widely known a film is, so a famous film with ten genres comes before
  a classic of one. Counting each film's genres in the same query would put it right, if it stays quick enough.
- **Pictures** are left out: posters belong to the studios, and TVmaze's licence covers its data. Wikimedia Commons has free
  photos of people, as [Wikipedia's](#wikipedias-images-through-the-server) are.
- **TMDB** was ruled out in December 2026: its terms bar use with a language model.

### More from Plex

Plex as a Source is built ([Sources](sources.md#plex)). Left from the plan:

- **Posters** need the token, so they would come through a media proxy, `GET /api/media/{source}/{key}`, which fetches
  the image, checks its type and size, and serves it from the app, behind the same checks as the rest of `/api` and
  with a limit of its own. The content security policy stays as it is.
- **Not checked yet**: whether any of the API needs a Plex Pass, its rate limits, how posters would behave with Plex's
  newer expiring tokens, and whether an `app.plex.tv` link opens the Plex app on a phone.
- **A Concept tied to an item on another Plex server** keeps its tie on import, though the rating key may name another
  item here. Passages' links from another server are already dropped.

### More from code repositories

- **Private GitHub repositories**, with `Sources:Git:Token`, read access to Contents only. GitHub allows 5,000 requests
  an hour with a token, and a private archive's download link lasts five minutes.
- **Other Git hosts, and history or blame**, would need Git in the image or a library such as LibGit2Sharp. Wait for a
  real need: files at one commit cover APIs, features, patterns and dependencies.
- **A deeper public API scan.** Roslyn would give exact C# symbols and references, but is a large dependency. Measure
  what the light scan misses on a real repository first.

### More MCP servers

Trusted websites and trusted MCP servers are built (see [Sources](sources.md#trusted-websites)). Still open:

- **An MCP server holding the reader's own text**, such as a personal notes server: its passages would count as the
  reader's, left out of exports on request, and admin-only unless opened to everyone, like Zotero. Needs a per-server
  setting, since `PersonalItem` today is per Source.
- **Choosing sites per journey**, from the trusted list, if one switch for all of them turns out too coarse.

### YouTube

- **A "Search YouTube" link** for the Concept needs no key, quota or terms work.
- **Videos found and played in the app** need a Google Cloud project and key, 100 searches a day by default, a published
  privacy policy and YouTube's terms linked, each video's "made for kids" status, stored data refreshed or deleted within
  30 days, and players of at least 200 by 200 pixels with nothing over them, so in a fixed panel, not on the map. Keep
  YouTube's order; no scores of our own.
- **Transcripts are out**: downloading them needs permission to edit the video. A video can be offered to watch, never
  cited.
- Openverse is not worth adding: its results repeat Wikimedia Commons, and it doesn't verify licences.

### More from checking citations

Checking that a citation's Passage supports its sentence is built ([Checking citations](using-the-app.md#checking-citations),
[ADR 0030](adr/0030-check-citations-after-the-text-is-saved.md)). Left:

- **Showing the quote** in a citation's note, in place of the app's guess at the closest part. It needs a data version, and a
  quote of a personal Passage kept back wherever the Passage's text is.
- **A Chat's replies**, when it draws on Sources.
- **A cheaper model to check with**, once it is known how well the one that writes judges.

### Wikipedia's images through the server

The browser loads a Concept's image from Wikimedia, which sees the reader's address. The server could fetch and serve
it instead, as Plex's posters would be.

### Markdown with citation keys

A journey exported as Markdown, with `[@citekey]` citations from Zotero's citation keys, ready for notes or a paper
that use the same `.bib` file.

## Exploring

### Generate a complete Knowledge Journey

Built: [planning](using-the-app.md#preview-a-journey-plan), [writing the plan](using-the-app.md#write-an-approved-plan)
and [the Agent's workflow](mcp-server.md#writing-a-whole-journey), with the reasons in
[ADR 0035](adr/0035-a-journey-plan-is-kept-by-the-server.md). Finish the evaluation before starting vector retrieval.

See [the evaluation](evaluating-journeys.md) for real-model coverage, quality, costs and limitations.

A reader could also explore an existing Cross-link as a Concept, with one parent and a link to the other endpoint.

### Historical Timeline

**Planned** (29 December 2026). The first of its steps, all but the view, is built:
[Dating a journey](mcp-server.md#dating-a-journey). A second view of a journey: a winding ribbon of time with its dated
Events around it. The prototype, with what it showed, is on the branch `worktree-timeline-prototype` in
`src/web/src/prototype-timeline`. Of three shapes, the switchback (long rows joined by round bends) won.

#### Words

- **Timeline**: the view. A Mermaid one stays a "timeline Diagram".
- **Dated Event**, "Event" in the app: something in time that a Concept's text describes. `DatedEvent` in code, as
  `JourneyEvent` is already the stream of writing.
- **Era**: a named stretch of a journey's time, which colours the ribbon.

#### What is stored (data version 42)

| Part        | Belongs to | Fields                                                                         | At most                        |
| ----------- | ---------- | ------------------------------------------------------------------------------ | ------------------------------ |
| Dated Event | A Concept  | Name (60), date, quote (300, optional), Visibility, the agent and model, when  | 20 a Concept, 500 a journey    |
| Era         | A journey  | Name (60), start and end, a Concept it is about (optional), who wrote it, when | 8, as only 8 colours tell apart |

- **Dates are kept as text**, in a small part of EDTF: `1841-03-04`, `1841-03`, `1841`, `163X`, `17XX`, `1617~` for about,
  `1617?` for disputed, `a/b`, and `a/..` for still going on. Years before the common era
  are negative, with 0 for 1 BCE. The server refuses a day that doesn't exist and an end before its start. Dates stay in
  the calendar their Source uses.
- **Evidence is a quote, looked for each time it is shown** in the Passages the Concept's text cites now, with
  `CitationCheck.IsIn`. No row points at a Passage, so writing afresh, bringing a Version back and merging can't break one.
  An Event whose quote is no longer cited stays, and shows as the writer's claim. A quote found means "cited", never
  "verified".
- **A public link** shows public Events only, and leaves out one whose quote is found only in personal text.
- **Eras don't overlap**, but may leave gaps. They aren't the map's branches: the Presidency's are, the Colonies' aren't.
- Deleting a Concept deletes its Events, and merging moves them. An Era outlives the Concept it is about.
- The journey file gains `events` on a Concept and `eras` on the journey. Files of older versions import with neither.

#### The api and MCP

- `GET /api/journeys/{id}/timeline` and `GET /api/public/{token}/timeline` give Events, with the citation each quote was
  found in, and Eras. They are apart from the journey's own answer, so opening a map stays as quick.
- `get_timeline` reads the same. A token without personal text gets none of it.
- `set_timeline` takes `concepts`, each with the whole list of this agent's Events there, and `eras`, the whole list.
  What is left out stays as it was, so a call can be repeated safely. All of it is saved, or none.
- It dates any Concept of a journey the agent may edit, as `add_section` does, but changes only its own Person's Events. Only
  the owner's agent replaces Eras another Person's agent wrote.
- It refuses a quote that isn't in a cited Passage, saying which, so the agent corrects it or leaves it out as a claim.
- Each Event says whether it is public or personal, with no default. Only the owner makes personal text public.

#### The view

- **A Map | Timeline switch in the toolbar**, shown once a journey has an Event. The map stays loaded underneath,
  so its place, zoom and folded branches are kept.
- **Choosing an Event moves the map's cursor to its Concept, without opening it**, as opening an unexplored one asks the model
  to write. **Read** goes to the map with the card open. Going back to the map unfolds the branch if it must.
- **Fit, + and − stretch time**, while text keeps its size, and the view scrolls only downward. A very short Event has a mark
  of its own and **Close up**.
- **"About" has soft edges** of a fixed size, as the notation doesn't say how wide it is.
- **A list of every Event, by Era**, beside the ribbon, or under it on a phone. It is the way in for screen readers and
  keyboards, and has the Concepts without dates at its end.
- Era colours are new ones, checked for colour blindness: the map's branch tints nearly vanish on the ground.
- It works on a public link, stops a Replay, and needs no new package.

#### In what order

1. **Stored Events, import, export and the MCP tools**, in one pull request, with an ADR and the glossary. Before it merges,
   an outside agent dates copies of the Presidency and Colonies through it, as a migration never changes once on `main`.
   Its answers are compared with the prototype's 104 hand-made Events. Done when all 47 terms have the right dates, each
   of the Colonies' has a match or a reason, and both journeys come through export and import the same.
   **Tried** (29 December 2026). An agent that saw only the journeys and the tools gave the Presidency 199 Events and the
   Colonies 85, with no call refused, and both came through export and import the same. Of the 104, 93 had the same dates at the
   same Concept, setting `~` and `?` aside. The rest:
   - Taylor's, Lincoln's and Theodore Roosevelt's terms had years where the 104 have days, as only the Presidents beside them
     give the days. No term had a wrong date.
   - Four Colonies Events that lasted were given their start alone: Plymouth, New Hampshire under Massachusetts, New Sweden and
     Dutch rule in Delaware. So was the Stamp Act Congress, whose last day the text doesn't give.
   - The Virginia Company's charter was passed over, and two that sum up the whole journey, on overview Concepts, were left out.

   The tools' descriptions now say to look at other Concepts for a date, and to give what lasted as a stretch. No agent has tried
   the new wording. Nothing about what is stored had to change. With 199 Events rather than 52, the view must cope with far more
   than the prototype drew.
2. **The view**, in a second one. Done when a journey of 500 Events opens and stretches without a visible wait, and
   keyboard, screen reader, phone and public link are tried.
3. **Later**, none of which changes what is stored:
   - a **Find dates** button with its Cost shown, editing Events in the app, and dates in journey plans;
   - lighting up an Era's Concepts on the map, and a chosen Concept's Cross-links across time;
   - **a ribbon that branches**: the Thirteen Colonies on parallel paths that meet at independence, or mathematics in several
     civilizations. An Event's Concept already has its place on the map to draw the paths from, but the paths need more
     width than the switchback leaves, so it wants a prototype of its own.

### Explore and verify a Concept

Let a reader ask for deeper research on one Concept. Start with an external Agent using search and MCP.
Compare new evidence with the current Sections and nearby Cross-links. Show conflicts, Sources, excerpts,
expected Cost and proposed edits. Let the reader accept each change separately and recover earlier text.
Try the colonies' taxation chronology, the Albany Cross-link and the uncertainty in meitnerium's half-life.
Include a sound Concept as a control for unnecessary edits. This is separate from discovering topics before writing.

### A side chat about a Concept

Noted 13 December 2026. A chat beside the map about the open Concept, seeded with it and its nearest neighbours, where
the reader can ask, go deeper or digress. A break from the focused, guided exploration. The chat is kept but not
exported. It could:

- add Concepts to the journey, where the model thinks they fit best;
- start a new journey in the background, which takes the current journey's settings and shows as a link from one
  journey to the other, "from the two dimensions of a journey into a third". Such a journey could start anchored to a
  Source's item;
- bring in a Concept with no link yet, joined to the journey later by a bridge.

**Proposed** (14 December 2026), with who may chat, Sources and privacy agreed the same day. Built in three steps,
the first useful on its own.

**First step: the chat, and adding a Concept from it.**

Built (14 December 2026): the Chat itself, kept, costed, private and deleted as below, the "Draw on Sources" switch,
adding a Concept from words selected in a reply, and telling the Owner how many other People have Chats in a journey
before they delete it. See [Chatting about a Concept](using-the-app.md#chatting-about-a-concept). As built, a reply's
citations are listed below it rather than opened as notes, as a Concept's are, and words picked in a reply go
straight to the map, with no menu of other choices yet.

- **What it is.** A new glossary term, **Chat**: a conversation beside the map about one Concept. Unlike a Question,
  nothing said there joins the Concept's text.
- **Private to its Person.** Each Person has their own Chat at each Concept, as they have their own Visits. Nobody
  else sees it: not the Owner, not others the journey is shared with, not an admin. An admin sees only what Chats
  cost, in Costs, as for any request. A Chat is kept on the server, but left out of the journey file, the public link
  and search. What a Chat turns up reaches others only as a Concept added from it, which needs edit access.
- **When others' Chats go.** Chats at a journey another Person owns go when the Owner deletes the journey or the
  Concept they are about. Before deleting the journey, the Owner is told how many other People have Chats in it, but
  never what they said. Sharing only ever widens, so it never takes a Chat away. A removed Person's Chats are deleted
  with their private journeys.
- **Where it shows.** "Chat" beside "Tell me more" and "More topics" opens a panel on the right of the map. The map
  gives way so that the open stone stays in view. The panel follows the open Concept, showing that Concept's Chat. Esc
  closes it and goes back to the text. On a phone it fills the screen, as the open Concept does.
- **What the model is given.** Each message sends the Concept's current Version, the route from the Start, and the
  names and summaries of its parent, its children and the Concepts it shares a Cross-link with. Then come the Chat so
  far, up to about 24,000 characters (the oldest messages are dropped first), and the new message. All of it goes in
  fenced as material, never instructions, as it may come from someone else's shared journey. The model may digress.
  Its rules ask it to say when it is guessing.
- **Sources, if the Chat asks for them.** Each Chat has a "Draw on Sources" switch, off by default and kept with
  the Chat.
  - Off, replies cite nothing, and the panel says so ("From the model, not checked against Sources").
  - On, each message first fetches passages from the journey's Sources, with the reader's message as the query, as a
    Question does. The reply cites them with the same small numbers and notes as a Concept's text.
  - Each reply keeps the Passages it cites. Replies written with the switch off stay uncited.
  - Sources make each reply slower to start, by up to the Sources' wait. They also make it dearer: up to 24,000
    characters of passages go with every message. The switch says so.
  - The Sources are the journey's, as the chatting Person may use them. On a shared journey, a reader's own Zotero
    library, never the Owner's.
  - Fetching and citing reuse `ConceptGenerator`'s reading of Sources and its `CitationFilter`, moved where both can
    call them.
- **No change to the AI seam.** `ILanguageModel.StreamTextAsync(instructions, input)` already serves: the server
  writes the Chat so far into the input, so no provider changes. A `ConceptChat` class beside `ConceptGenerator`
  builds the input. It streams the reply as NDJSON, as a Question's answer does, and saves both messages once the
  reply is complete. A reply that fails or is stopped saves nothing, as an unfinished Section saves nothing.
- **Routes.**
  - `GET` and `DELETE /api/journeys/{id}/concepts/{conceptId}/chat` read and clear the Person's own Chat.
  - `POST` adds a message: at most 2,000 characters, and an answer of `409` while a reply is still being written.
  - `PUT .../chat/sources` turns Sources on or off for the Chat.
  - A signed-in Person with read access may chat, at their own cost, as a Chat changes nothing in the journey. Public
    links never may: they have no Person, and never reach the AI.
- **Kept as.**
  - A `Chat` row: journey, Concept, Person, and whether it draws on Sources.
  - Its `ChatEntry` rows (`ChatMessage` is taken by the AI library): when, who spoke (the reader or the model), the
    text, the model's name, and, once Sources come, the cited Passages.
  - They are deleted as above. Deleting one Concept, now being built, must take its Chats with it.
- **What it costs.** Each reply is a Model Call of the new kind `RequestKind.Chat`. It is counted at the Concept,
  shown in Costs, and counted against the writing limit like a Question. The input grows with the Chat, so a long Chat
  costs more per message; the 24,000-character cap holds that to about a Concept's worth. Sources add their passages.
- **Adding a Concept from it.** With edit access, select words in a reply, as in a Concept's text, to explore them.
  This makes one naming call, as a Highlight does, that also picks the best parent from the explored Concepts, the
  Concept the Chat is about included. The new Concept joins the map Unexplored under that parent, marked Yours, with a
  new Origin, Chat. It lands where it fits, not under the Concept you chatted at. A note in the panel says where
  ("Added under Tephra") and leads there.

**Second step: a journey started from a Chat.** Built on the server (15 December 2026): words selected in a reply
start a journey of the Person's own, written in the background, with the same Sources and tied to the Concept's
Source item, and a `JourneyLink` keeps where it came from. See
[Journeys started from a Chat](using-the-app.md#journeys-started-from-a-chat) and
[ADR 0014](adr/0014-journeys-started-from-a-chat.md). The web app's part is listed there.

**Third step, on hold: a Concept with no link yet.** Connections always form a tree, and the tree lays out the map. A
Concept with no parent would be a second root, a new kind of map and a new layout. Wait for a real need. A Concept that
fits nowhere can go under the Concept the Chat is about, as the first step does.

**Later, if wanted:** a Person's own export of their Chats, apart from the journey file, which is made to be shared.

### A loose topic, bridged to the map

Noted 15 December 2026. The least guided way to grow a journey. Today it grows through a stone's Related Topics, then
"Tell me more", Questions and Highlights, then words from a Chat placed where the AI says they fit. Here the reader
names a topic on its own, with no link to the map, then asks the model to find a way to it from the map, or from a
stone they pick, in about as many steps as they choose. "Six degrees of Kevin Bacon, but for information": the fun is
in how two things connect. It answers the side chat's third step, on hold above.

**Proposed.** Not decided. Step 1 is built, on the server (data version 26) and on the map: see
[ADR 0016](adr/0016-bridges-to-loose-topics.md) and [Loose topics and Bridges](using-the-app.md#loose-topics-and-bridges).

- **New words, checked against CONTEXT.md.** A **Loose topic**: a topic someone named that is not on the map yet. It
  is not a Concept, so "topic" fits. A **Bridge**: the chain of new Concepts the model makes from an explored Concept
  on the map to a Loose topic, each joined by a Connection. "Bridge" is the side chat's own word; "route" is taken, as
  the Chat's "route from the Start". A **Hop**: one Connection on a Bridge, which reads as a sentence, "from, label,
  to", as a Cross-link does. Two new Origins: **Loose**, for a Loose topic once joined (Chat when it came from a Chat's
  reply), and **Bridge**, for the stones between.
- **Whose is what** (*decided*). A Loose topic is always its maker's: Yours to them, their name to others, whoever
  bridges it. A Bridge is always the model's, as Suggested topics are, so `Concept.IsReaders` leaves Bridge out.
- **The layout: keep the tree.** `KnowledgeJourney.Root` is the one Concept with no parent, `layout.ts` lays out from
  `rootId`, and Replay, export, Sides and Tones, and deleting a branch all assume one root. So:
  - *A parentless stone on the map* (a second root) is rejected: a new kind of map, as the side chat said.
  - *Parking it under the Start, then moving it* is rejected: a Connection is the path taken; moving it rewrites that.
  - *A Cross-link only* keeps the layout but loses the chain, the point of the idea.
  - **Recommended: a tray beside the map, not on it.** Loose topics wait in a small tray at the map's edge, drawn as
    ghost stones apart from the tree, as long as anyone likes. A Bridge hangs from an explored Concept as an ordinary
    branch, with the Loose topic last, so the map stays one tree and only the tray is new to the layout.
- **Where it shows, and the reader's steps.** The tray is for those who may add to the journey; others who can only
  read, and the public link, never see it.
  1. "New topic" on the board (and later, "Keep loose" in a Chat reply's selection) adds a Loose topic to the tray. A
     typed name needs no AI. A name already explored on the map just opens that Concept.
  2. "Bridge it" on a Loose topic opens a small panel: **from** "anywhere on the map" or a stone picked on the map;
     **how far**, a tuner with no numbers on it (below); and "Draw on Sources", as in a Chat.
  3. While it works the panel shows plain steps as they happen ("Reading the map", "Trying a way through Tephra",
     "Checking hop 2 against Wikipedia"), and what it has cost so far. It finishes on the server if the reader leaves
     ([ADR 0007](adr/0007-writing-finishes-on-the-server.md)).
  4. The Bridge joins the map as soon as it is checked, and **materializes one Hop at a time**: the map makes room for
     the whole run at once, then each stone and its Connection appear in turn from the stone it starts at, ending on
     the Loose topic as it leaves the tray, with its Hop's label on the Connection and a mark, cited (with its
     Passage's number) or "from the model, not checked". With less motion asked for, it appears at once. Its stones
     are Unexplored, and the run is marked as one (a shared outline; pointing at one lights the rest).
  5. On any stone of a Bridge: **Remove bridge** and **Try another**, which asks again, perhaps further, and replaces
     the Bridge only once a new one is made, so a "no bridge" the second time loses nothing.
- **How far: a tuner, not a number** (*decided*). The panel shows how far the Bridge may reach as something to drag or
  turn, such as a slider from "close" to "far" drawn as stepping stones that spread apart, with no numbers. The server
  maps each setting to a range of Hops, kept in its settings, and the model may use any number within it. To start:
  three settings, close (1 to 2 Hops), middling (2 to 4, the default) and far (4 to 6), tuned once it is used. The
  server checks the count against the range. A Hop is a Connection, and the last Hop ends on the Loose topic itself,
  so a 1-Hop Bridge hangs it straight off the stone it starts at with no new stones. Further reads as more surprising
  and less sure, which the tuner should say in words.
- **When there is no Bridge.** With few Hops and topics far apart, a good Bridge may not exist. The model may answer
  that, with a short reason, rather than force one, and the panel says: "Couldn't build a bridge from Tephra to Jazz
  harmony this close. Try letting it reach further, or bridge from another stone." Nothing joins the map. Its rules
  say plainly that no Bridge is a good answer, and a weak or invented Hop a bad one.
- **Built at once, then checked hop by hop.** The server asks for the whole Bridge in one call, so the model plans
  with the whole map, the target and the range of Hops in view, then checks each Hop against its evidence, all before
  anything joins the map. Asked stone by stone instead, as in a Wikipedia race, each step sees only where it is, and
  [LLM-WikiRace](https://arxiv.org/abs/2602.16902) found models then loop rather than replan. Materializing one Hop at
  a time on the map gives the feeling of a Bridge built step by step without that cost.
  - *Repair, not restart:* when a Hop fails its check, only the part of the Bridge between the good stones either side
    of it is asked for again, with what failed named, once.
- **Does writing the stones make a better Bridge?** Partly. Planned from names and summaries alone, the model judges
  each Hop on what it already believes, which is where invented links come from. What helps is *evidence per Hop*,
  not a Concept's whole text: the Hop's Passages from Sources, or Wikipedia's links between the two articles, which the
  checks already fetch, and which the repair step gives back to the model. Writing every stone first would cost a
  Concept's worth per Hop before the reader knows they want the Bridge, and a Concept's text is written for reading,
  not for the link. So stones join Unexplored, and **Write the bridge**, offered on a Bridge, explores its stones in
  order, each written with the stone before and after it in mind, so that its text says how it links them: a Bridge's
  version of a goal steering the prompt ([ADR 0011](adr/0011-a-journey-goal-steers-the-prompts.md)). Worth testing in
  step 1: on long Bridges, compare names-only planning with planning that is given the explored stones' text.
- **Preview, or straight onto the map? Straight on** (*decided*). A preview would need a store of Bridges held until
  kept, their expiry and a recheck that the map hadn't changed. Removing a Bridge does the same job with what the app
  has, and Unexplored stones cost nothing to throw away. A preview comes later, with choosing between Bridges.
- **Removing, and what goes back to the tray** (*decided*). Removing a Bridge, or deleting any stone above one, takes
  that branch off the map as deleting a Concept does today, asking first and saying how much goes. Within what goes,
  every stone that began as a Loose topic, whoever made it, goes back to the tray, still theirs; the model's Bridge
  stones, and whatever grew from the stones, are deleted. For example: Bea bridges her Loose topic Jazz harmony from
  Ada's stone Tephra; Ada explores along the Bridge and adds a Highlight under it; Ada then deletes Tephra. Jazz
  harmony returns to the tray as Bea's; the Bridge's stones and Ada's Highlight are gone. Removing a Bridge is the
  Owner's, as deleting is, and its asker's while its branch holds only its own stones, all still Unexplored: exploring
  one counts as growth, since someone spent on it.
- **Two of one name.** A Bridge's stones, and its Loose topic, are left out of the step that turns an Unexplored
  topic whose name is already explored into a Cross-link, since that would cut off the stones after it. Built in step
  1 (*changed*): the database keeps one explored Concept of a name a journey, so exploring a stone whose name is explored
  elsewhere by then leads to that Concept, as a Related Topic does, and the stone stays on the Bridge, Unexplored, with
  no Cross-link. The map never holds two explored Concepts of one name.
- **What the model is given and asked.** One JSON call: the explored Concepts, each with its summary, its parent and
  its Cross-links, up to about 24,000 characters (furthest from the picked stone dropped first); the Loose topic; the
  goal; the range of Hops; and the stone to start at, if picked. With none picked, the stones deepest from the Start
  are dropped first. The explored Concepts are numbered, as Passages are, and all is fenced as material, as a Chat's
  is. It returns either a Bridge (the number of the stone it starts at, and for each Hop the next topic's name, a
  label that makes "from label to" a true sentence, and a `why` of at most 7 words) or no Bridge, with its reason. Its
  rules: each Hop a direct, factual relationship a knowledgeable reader would accept, never a shared theme; real,
  specific topics only; no name already on the map.
- **The server checks before anything joins the map**, and again as it saves, since the map may change during a slow
  call. The Hops are within the range; the start stone is still there and explored; the Loose topic is still in the
  tray and its name still not explored; Hop names differ from each other, the Loose topic and the start stone, and
  none is explored on the map (refused in step 1; passing through it, shortened, comes with the checks in step 3);
  names and labels fit `MapLimits`. While one is being made, a second Bridge
  for its Loose topic is refused (`bridging`), and deleting the Loose topic or the start stone waits; the start stone
  can still be written to meanwhile (step 1). Then each Hop is checked:
  - *Wikipedia, at no AI cost:* whether either article links to the other, through the API's
    [`prop=links` with `pltitles`](https://www.mediawiki.org/wiki/API:Links), which exists to check exactly that.
  - *Sources, when drawn on:* `PassagesAsync` with the Hop's sentence as the focus, then one small call per Hop that
    returns an exact quote supporting it, or none, as in [Checking citations](using-the-app.md#checking-citations). The server
    keeps the quote only if it is in the Passage. Still "cited", never "verified".
  - A Hop that fails and can't be repaired is marked, not hidden.
- **Honest risk: invented links.** Models fill gaps with plausible bridges, and the longer the chain, the worse: on
  [LLM-WikiRace](https://arxiv.org/abs/2602.16902) the best model reached the target in under a quarter of hard games,
  and models looped rather than replanned. [Reasoning on Graphs](https://arxiv.org/abs/2310.01061) and
  [graph-constrained reasoning](https://arxiv.org/abs/2410.13080) cut invented paths by making each step exist in a real
  graph. Here Wikipedia's links are that graph for public topics, Sources' Passages for the rest; a Hop with neither
  says so.
- **Time and cost.** One reasoning call over the map, plus one small check per Hop with Sources on: roughly a few
  Concepts' worth, more with Sources. Each is a Model Call of a new kind, `RequestKind.Bridge`, counted at the stone it
  starts at (at the Start for a "no bridge" with none picked) and shown in Costs and the Person's own costs. Against
  the writing limit it takes one permit while it is one call, more once the Hop checks add calls; making a Loose topic
  calls no model, so it takes none, and the tray holds at most 50 a journey. A time limit, as a Chat's three minutes.
  - *A cap per Bridge*, set in the server's settings, 10¢ to start: the server adds up each call as it is recorded and
    starts no further call once past it. A call under way can still go over, bounded only by its output limit.
  - *Reaching the cap with no Bridge* loses nothing that can be kept: what it spent is spent, but what it found so far
    (a plan, Hops already checked) is kept for one more try. The panel asks once: "It needs more thinking to find
    this one. Let it spend up to 30¢ more?" Yes runs one more try, with more room to reason, from where it got to,
    under a bigger cap, 30¢ to start: what was spent is sunk, but finding the Bridge is the fun.
    If that fails too, within its own cap, the Bridge failed, said as above, and nothing more is asked. No asks
    nothing more, and nothing joins the map.
- **What needs Duet** (the AI providers code): a higher reasoning effort and a larger output limit for this request,
  and more for its one more try, since `ChatClientLanguageModel` sets every call to low effort and 8,000 tokens; and
  later, a model that searches Sources itself, hop by hop, as tools, which `ILanguageModel` doesn't offer
  ([ADR 0005](adr/0005-one-seam-for-every-ai-provider.md)). Agents searching with a budget do better when told what is
  left ([budget-aware tool use](https://arxiv.org/abs/2511.17006)). The rest is the app's own.
- **Data and api, in outline.**
  - A `LooseTopic` row: journey, name, why, Person and Reader who made it, when, and the Chat entry it came from, if
    any. Kept for good: the tray is the rows no Concept points at, so deleting any branch puts them back by itself.
    It goes in the journey file, and comes back on import, but never in the public link. Data version 26 (25 is
    journey-from-chat's).
  - A `Bridge` row: journey, the stone it starts from, the Person who asked (and their name), its reach, when. It is
    what "its asker may remove it" checks, and later steps (checks, choosing between Bridges) hang from it.
  - A Concept gains its Bridge, the label of its Hop and the Passage that supports it, for Bridge stones and the
    joined Loose topic, and for that one, its Loose topic. Its Why is its maker's if they gave one, else the Hop's.
  - The public link shows Bridge and Loose stones, by name and label only, where something explored lies beyond
    them; it keeps only stones reached through explored ones today, which would cut those branches off.
  - Replay shows Bridge stones at the time they were bridged.
  - `layout.ts`: an Unexplored stone with children is new. It must count as unfolded, and `Resolve`, which removes an
    Unexplored topic whose name is explored, must not orphan the stones after it.
  - `POST` and `DELETE /api/journeys/{id}/loose-topics[/{looseId}]`; the journey view lists `looseTopics` for those
    who may add to it.
  - `POST .../loose-topics/{looseId}/bridge` with `{reach, from?, drawOnSources}` streams progress as NDJSON, then
    `bridged` with the Bridge's new Concepts in order, or `noBridge` with the reason, or `capReached` with what one
    more try may spend, then `done` or `error`. `POST .../bridge/more` gives the one more try.
  - `DELETE .../bridges/{bridgeId}` removes a Bridge; deleting a Concept puts back every Loose topic in its branch.
    `{ replacing: bridgeId }` on a new Bridge is Try another.
- **Sharing, locking and public links.** A Loose topic and a Bridge add to the journey, so both need edit access, and
  a Lock held by someone else refuses making, bridging and removing with 423 `locked`. Asking for a Bridge costs the
  Person who asks. A Loose topic in the tray is removed by its maker or the Owner. The public link never shows the
  tray, and never reaches the AI.

**Build steps, smallest useful first.**

1. "New topic" and the tray; "Bridge it" with the reach tuner and an optional stone; the model's own knowledge only,
   every Hop marked "from the model, not checked"; no Bridge as an answer; materializing on the map; Remove bridge,
   Try another, and Loose topics back to the tray on deleting. Try it on real journeys to see whether low effort gives
   good Bridges.
2. The cap and its one more try (*built*: the server in
   [issue 25](https://github.com/NitroDevs/lapillos/issues/25), then the web in
   [issue 27](https://github.com/NitroDevs/lapillos/issues/27)). Until Hops are checked, a try's further calls are the
   model asked again when its Bridge doesn't fit the map.
3. Checking Hops: Wikipedia's links, then Sources with quotes, and the repair of failed Hops.
4. "Write the bridge", each stone written knowing its neighbours on the Bridge (*built*: the server in
   [issue 24](https://github.com/NitroDevs/lapillos/issues/24), then the web in
   [issue 26](https://github.com/NitroDevs/lapillos/issues/26)).
5. "Keep loose" from a Chat's reply (*built*, as **Keep for a bridge**: the Loose topic records the Chat entry it came
   from, but doesn't yet join the map with the Origin Chat), then a Chat about the journey, not tied to a Concept
   (*built*: see [Chatting about the whole journey](using-the-app.md#chatting-about-the-whole-journey)).
6. With Duet: higher effort for Bridges, then the model searching Sources itself within a budget it is told.

**Later: two or three Bridges to choose from.** [Six Degrees of Wikipedia](https://github.com/jwngr/sdow) finds and
draws every shortest path between two articles. Bridge it could likewise offer two or three Bridges, through different
stones, drawn side by side as dashed previews, with the reader keeping one. That is where a preview earns its keep. It
costs one planning call per Bridge, and checks for each.

**The estimate** (*decided*). "Bridge it" shows what a Bridge may cost only in its tooltip, as a range from the
settings chosen and the cap ("About 2¢ to 10¢"), not loudly in the panel.

**To tune once tried.** The tuner's ranges and both caps start as above, to be tuned once Bridges are tried on real
journeys.

### A journey started from a topic

A reader can start a journey from a topic on the map, without a Chat. There are two reasons to do this instead of
exploring further in the same journey:

- **A tangent**: a journey of its own keeps the first one focused.
- **A different goal or perspective**: "Lava, for a geology exam" and "Lava, for a novel set in Iceland" are two
  journeys, not two branches of one.

It follows [ADR 0014](adr/0014-journeys-started-from-a-chat.md), as a journey started from a Chat does. It belongs to the
reader, reading the first journey is enough to start one, and a `JourneyLink` from the topic keeps where it came from.
So the ripples, "Journeys started here" and "Started from …" need nothing new.

- **On the card**: "Start a journey from this topic…", for anyone who may read the journey.
- **The same setup as New journey on the home screen.** The name starts as the topic's and can be changed. The Sources
  start as the first journey's, as far as the reader may use them, rather than the reader's defaults. The goal starts
  empty, with the focus there, since a new goal is the usual reason. The Source item the topic, or the nearest topic
  above it, is tied to carries over, as from a Chat.
- **"Knows where it came from"**: the reader chooses, with a checkbox in the form, off by default. On, the Start is
  written knowing the topic it came from: that topic's summary, and the first journey's goal when the reader owns it.
  The Start can then say how it connects, and leaves out what the reader has just read. Off, the journey starts fresh,
  as if from the home screen, with only the link back.
- **More than one journey per topic**: each start makes a new journey, since different goals are the point. Unlike
  Chat, which finds the same words' journey again, there is no lookup. The form says "You started 1 journey from this
  topic", with a link that opens it.

Server side: [#28](https://github.com/NitroDevs/lapillos/issues/28), with Duet: built, as in
[Journeys started from a topic](using-the-app.md#journeys-started-from-a-topic). The web side is the card action and the form.

### A journey overview

A page about one journey, opened from its row in the Library without loading the map, and from the Menu inside the
journey. It shows how the journey was set up, what it has become, and how the reader has gone through it. Each journey
looks different, so the overview shows its shape rather than a form of fields.

**How it was set up**

- The goal, the Sources in order, and the model or models that wrote it, each with how many topics it wrote.
- **How it began**, as one line at the top:
  - "Started here", from the home screen, with the name typed, a picture, or an item of a Source (such as a file in a
    repository);
  - "Started from a Chat at Lava, in Volcanoes", or "Started from the topic Lava, in Volcanoes", linking back;
  - "Started by Claude Code", an agent over MCP, by its token's name;
  - "Imported on 3 May 2026, from a file exported on 1 May 2026", from Import or an agent's `import_journey`.

  The server keeps how each journey began: its way (home, Chat, topic, agent or import), the agent token's name, and,
  for an import, when the file was exported. A file doesn't say who exported it, so neither can the overview.
- "Knows where it came from", for a journey started from a topic, now kept too.
- Who has written in it: the app's model, People, and agents by their token's name.

**Facts, worked out from the journey, without asking the AI**

- Started on, last read, and how many days it has been read on.
- Topics explored out of those on the map; the deepest branch, and which one; the topic with the most Related topics.
- Cross-links and Bridges, and the journeys started from it.
- The words written, the passages cited, and which Source gave the most.
- Highlights, Questions asked, and Chats (the reader's own).
- The topic read most often, and the one read longest ago.

Only facts that say something about this journey are shown. A journey with no Bridges shows none, rather than "0
Bridges".

**Small pictures that differ from journey to journey**, each drawn in SVG with no chart library:

- **Its shape**: not the minimap. The minimap is a way to move around the map: it draws the map as laid out, where the
  stones are, at whatever size the journey has. The shape is the tree itself, drawn the same size for every journey
  and with no names, so journeys can be compared side by side, as in the Library. Its marks can say what the minimap
  can't:
  - each topic's depth, so a broad, shallow journey looks unlike a long, narrow one;
  - the order things were explored in, as rings growing out from the Start;
  - Cross-links and Bridges as the only lines across;
  - which topics the reader has read, filled in, and the rest outlined.

  If the minimap gives most of this already, the shape can be left out and the overview can show the minimap's drawing
  instead.
- **When it was read**: a strip of the days since it began, each marked by how many Visits it had, showing bursts
  and gaps.
- **What it was written from**: one bar split by Source, by the passages each gave, with the model alone as its own
  part.
- **Where attention went**: the same small tree, with the topics read, highlighted and asked about most marked more
  strongly.
- **What it cost**, for its owner: the total, split by kind (exploring, Tell me more, Chat, Bridges and so on), and how
  it grew over time.

**Who sees what**

- Visits, Highlights, Questions and Chats are the reader's own, so each reader's overview shows their own reading.
- Costs are shown to the owner only, as on the Costs page today.
- A public link shows no overview, or only the setup and the shape.

**Built from what is kept already**: the map, Sections with their writers and models, Passages, Versions, Visits,
Highlights, Chats, journey links and the costs per journey. One server endpoint can work all of it out with no AI:
`GET /api/journeys/{id}/overview`. In the Library, the overview loads on demand, not with each row.

Server side: [#32](https://github.com/NitroDevs/lapillos/issues/32), with Duet: built, as in
[A journey overview](using-the-app.md#a-journey-overview), keeping how each journey began and who made each Highlight
(data version 28). The web side is the overview page, its pictures, and opening it from the Library and the Menu.

**Later, if wanted**: a sentence or two from the AI on what the journey covers and what it hasn't touched yet, asked
for and paid for only when the reader asks.

### More

- **Archiving journeys**: built. See [Archiving a journey](using-the-app.md#archiving-a-journey).
- **Deleting one Concept**: built. See [Deleting a Concept](using-the-app.md#deleting-a-concept).
- **Searching by meaning**: the first step is built: the model gives a few other names for each Concept, and search
  finds them. See [ADR 0009](adr/0009-search-by-other-names-before-embeddings.md). Embeddings are the next step if
  that isn't enough.
- **The example journey for everyone**: [the example](using-the-app.md#the-example-journey) as one journey that everyone signed in
  explores and adds to together, with this repository, at the release's tag, as a Source. The repository Source reads a
  branch's newest commit, so it needs a way to stay at a tag. Each deployment would replace the journey, with what people
  added, so that nothing in it is out of date; the app would say so where they add to it, and they can start one of their own to keep
  (issue 199).
- **More kinds of Asset**: built for Wikipedia's own recordings, films and PDFs, kept as addresses, never files. See
  [Sound, film and documents](using-the-app.md#sound-film-and-documents). Other Sources can give them too.

## Diagrams and journey Assets

**Decided** in [ADR 0024](adr/0024-diagrams-and-journey-assets.md). Follow
[issue #13](https://github.com/NitroDevs/lapillos/issues/13) for progress. Each row has a GitHub issue with acceptance
criteria. Link the implementation PR to its issue and #13. Close the child after merge to main and record the merge
commit. Keep #13 open until its children are resolved. Move delivered behaviour into the user and agent guides.

| Issue | After | Deliverable |
| --- | --- | --- |
| [#53](https://github.com/NitroDevs/lapillos/issues/53) | — | Evaluate server-side Mermaid rendering in .NET |
| [#54](https://github.com/NitroDevs/lapillos/issues/54) | #53 | Render inline Mermaid Diagrams and open an expanded view |
| [#55](https://github.com/NitroDevs/lapillos/issues/55) | — | Keep Assets in a Knowledge Journey and associate them with Concepts (built, as below) |
| [#56](https://github.com/NitroDevs/lapillos/issues/56) | #54 and #55 | Save an inline Diagram as an Asset without changing its Section (built in #77 and #81) |
| [#57](https://github.com/NitroDevs/lapillos/issues/57) | #77 | Let an external agent extract existing Diagrams through MCP (built, as below) |
| [#58](https://github.com/NitroDevs/lapillos/issues/58) | #56 | Offer optional automatic Diagram Extraction (server built, issue 85, as below) |
| [#91](https://github.com/NitroDevs/lapillos/issues/91) | #85 | Find a kept Diagram from a Section carried into a new Version (built, data version 33) |
| [#59](https://github.com/NitroDevs/lapillos/issues/59) | #55 | Accept reader and agent supplied PDFs as journey Assets (server built, issue 92, data version 34; app to come) |
| [#60](https://github.com/NitroDevs/lapillos/issues/60) | #59 | Use a supplied PDF as cited material when requested (built, as in [Citing a PDF](using-the-app.md#citing-a-pdf)) |
| [#203](https://github.com/NitroDevs/lapillos/issues/203) | #55 | Keep a place with a journey, opened in Google Maps (built, data version 39, as below) |

The [renderer evaluation](../tools/MermaidEvaluation/README.md) and
[Inline Diagrams](using-the-app.md#inline-diagrams) are built. See
[Writing Diagrams](mcp-server.md#writing-diagrams) for the supported Mermaid subset.

### Journey Assets (#55)

Built at data version 30, with images supplied through the app or an agent as the first Assets, as
[Assets](using-the-app.md#assets) describes. Chosen there, for Sean to confirm or change:

- **Files on the data disk, beside the database**, in `Assets:Folder` (`/data/lapillos-assets` on Fly), as the File
  experiment's settled design had it, not in the database: an upgrade keeps up to three earlier databases beside the new
  one on Fly's 1 GB disk, and images in the database would be copied each time. The daily copies off
  the server, and an admin's backup download, hold the files too ([ADR 0025](adr/0025-asset-files-in-backups.md)).
- **Limits**: 5 MB an image, as a Picture; 50 Assets and 12 MB a journey, so that an export, which carries them in
  base64, still fits an import's 20 MB; 200 MB for the server, `Assets:TotalMegabytes`.
- **Who**: anyone who may add to the journey supplies and links; the owner, or whoever supplied it, deletes it; only the
  owner makes one public. Not behind a switch, as supplying an image costs nothing and the app is invite-only.
- **Personal at first**, every one, since supplying material is no permission to publish it.
- **Checked by its bytes**: JPEG, PNG, GIF or WebP, read far enough to find a sensible size; never SVG. The server keeps
  the bytes as given, so a photo may keep where it was taken. The web app is asked to make an image smaller before
  sending it, as it does a Picture, which drops that; an agent's image is kept as the agent sent it.

### Diagram Assets (#56, server in #77)

Built at data version 31, as [Diagram Assets](using-the-app.md#diagram-assets) describes, with the reader controls in #81. Chosen there, for Sean to confirm or change:

- **One occurrence is a Section's id, where its fence starts and its text.** The server finds the Section's completed
  Mermaid fences itself, by the web app's rules (`MermaidFences`, checked against `mermaidFence.ts` on thousands of
  texts while it was built), and refuses a choice that no longer matches. The same occurrence again finds its Asset,
  for as long as its Section is kept.
- **The text is kept in the database, not as a file**, as a Diagram is at most 4,000 characters: it is in every copy of
  the database, unlike an image.
- **Only a Diagram the preview draws is kept**, so that a Diagram Asset can always be shown. An agent's Extraction
  (#57) may want any completed Mermaid fence instead.
- **A Diagram from a personal Section stays personal** until that Section is public, and for good once it has gone.

The same operation, `JourneyWriter.ExtractDiagramsAsync`, serves #57 and #58, which add who extracts it. It keeps a batch
in one change (#89): the Sections, what was kept before and the room left are read once, however many Diagrams there are.

### Extraction by agents (#57)

Built as two MCP tools, `list_diagrams` and `extract_diagrams`, as [Extracting Diagrams](mcp-server.md#extracting-diagrams)
describes, through `JourneyWriter.ExtractDiagramsAsync` with the token's name as the agent. No change to what is stored.
Chosen there, for Sean to confirm or change:

- **A token that includes personal text**, for keeping: every kept Diagram starts personal, and a token without personal
  text could neither read, link nor name what it kept.
- **Only Diagrams the app draws**, as in the app, so that a Diagram Asset can always be shown. The others are listed with
  `supported` false and answered `notSupported`.
- **A Concept's current text** for `conceptId`; an earlier Version's Section is kept only when named by its id.

### Automatic Extraction (#58, server in #85)

Built at data version 32, as [Keeping Diagrams as you write](using-the-app.md#keeping-diagrams-as-you-write) describes,
with the web app's control on the You page still to come. Each Person's own choice, `People.AutomaticDiagramExtraction`,
applies to their writing and their agents'. Chosen there, and kept by Sean on 20 December 2026:

- **Kept as each piece of writing finishes, before the reader hears it has**, so a Diagram is there when the text is,
  at the cost of a moment's delay. No Model Call, by the same operation as Save as Asset.
- **Failures are only logged**: a full journey keeps those that fit, an error keeps none of that writing's Diagrams, and
  the writing stays.
  The reader isn't told; Save as Asset still works once there is room.
- **Writing a Concept afresh counts as new writing** for each of its Sections, as the issue lists rewriting. Bringing
  back a Version doesn't.

### Map Assets (#203)

Built at data version 39, as [Map Assets](using-the-app.md#map-assets) describes and [ADR
0033](adr/0033-a-place-is-kept-and-its-link-is-built.md) decides, with the app's part in #205. Later, from the same stored data:

- **A live map in the app**, through the Maps Embed API, for servers whose admin sets a key: loaded only when the reader
  asks, saying that Google then sees their address.
- **Directions and Street View**, which need fields of their own.
- **Places suggested by the AI** for a Concept, and one map of all a journey's places.

### Extraction and supplied material

Start with **Save as Asset**, **View Asset** and **Show Assets**. A reader can save a useful Diagram even when
**Automatically save diagrams as Assets** is off (the default). Manual, MCP and automatic Extraction should share
one operation. Repeating it on the same occurrence should find the saved Asset. Never save a partial stream.

For a PDF, first prove that a reader and an authorized agent can each supply one document and associate it with
two Concepts. Decide storage limits, privacy and export portability before accepting files. Test that sharing
a journey or exporting it respects restrictions on both the PDF and its Passages. Associating the PDF with
a Concept grants no additional access.

Let the reader choose the PDF for a cited answer. If it has no readable text, keep it available as an Asset
and explain why it cannot supply cited Passages. Defer optical character recognition (OCR). Decide separately
whether to suggest Related Topics, expand a Concept or build a Bridge. The server does this now ([ADR
0026](adr/0026-cited-answers-from-a-journeys-pdfs.md)). Still to decide:

- **Suggesting from a PDF**: Related Topics, a new Concept or a Bridge.
- **A Chat that reads a PDF**, which sends its parts again with each turn.
- **Reading scans** (OCR), and figures and tables as such rather than as loose words.
- **Public citations of a public PDF**, with its title and page. Now they are kept back whether or not it is public.

Later candidates include screenshots, code examples, figures and tables extracted from PDFs, journey-wide collection
and synchronized Embeds. Revisit Embeds only if readers need edits to propagate to existing Sections.

## Agents

### Lapillos as an MCP server

**Step 1 built** (15 December 2026), off by default, as in [Lapillos as an MCP server](mcp-server.md): from [issue 12](https://github.com/NitroDevs/lapillos/issues/12), one
published schema for a journey and its parts, which import writes whole and an MCP endpoint, `/mcp`, writes in pieces,
live, through the same validation. The app checks a journey's structure, not whether it is true. An agent in a reader's
editor or terminal, acting as that Person through an Agent token, can build a journey from its own understanding of a
code base while it talks with its user, marked as its own, and the user carries on in the app. Repositories can ship
such journeys as journey files. An agent can also read journeys and follow where its user is reading. See [ADR 0017](adr/0017-one-journey-schema-for-import-and-an-mcp-server.md).

**Step 2 built** (15 December 2026), off by default behind `Mcp:Sources`: agents search and browse the Sources the app
holds (Zotero, Plex, folders on the server's disk, trusted MCP servers) and cite what they find, by ref if they like.
See [ADR 0019](adr/0019-agents-search-the-sources-the-app-holds.md). Still open, if ever wanted:

- **Asking the app's model to write for an agent**: Explore, Tell me more, a question, through the journey's Sources and
  model, behind a switch and a "may spend" token, with its own limits and Costs by token (`ModelCall.AgentTokenId`,
  there since data version 27 and never set). Likely never needed: a local agent writes better without the cost or
  time limits, and search already reaches the Sources it lacks.

## AI providers

- **A cheaper model for Related Topics only** was looked into and left: that call is 30% of what exploring a Concept costs,
  so a model at half the price would save about 15% ([issue 191](https://github.com/NitroDevs/lapillos/issues/191)).
- **A provider per journey**, if it is ever asked for. Each Section already records its model.
- **A key per person, entered in the app**, needs sign-in first, and keys stored encrypted, write-only and never shown
  again.
- **Tests against the real providers**, run only when a key is set, never in GitHub Actions unless secrets are added
  on purpose: text streams and stops when cancelled, the Related Topics JSON reads, citations come in the `[n]` form,
  and a wrong key's message doesn't contain the key.
- **Prompt caching** isn't worth it while the fixed instructions are a few hundred tokens. Look again if they grow.

## Hosting

- **A service worker for the [installed app](using-the-app.md#installing-it-on-a-phone).** Left out: offline use is of
  little value when writing needs a provider, and one app's service worker broke its Access sign-in.
- **Losing less than a day.** [Litestream](https://litestream.io/) copies changes about every second, at the cost of a
  second process.

### Inviting others

**Decided** (13 December 2026): invite-only sign-in with one-time links, roles, sharing and public links, in
[ADR 0008](adr/0008-invite-only-sign-in-with-one-time-links.md), designed in [Sign-in and sharing](sign-in-and-sharing.md).
What was noted before, still true:


- Sign-in for each person, per-person spending limits, and every request checked against the journey's owner, with
  tests. The owner is a stable id, not an email address.
- Three promises, and what they take: that people can't see each other's journeys (easy); that whoever runs it doesn't
  casually see them (no text in logs, few people with access, encrypted copies); and that whoever runs it can't see
  them even if they try. The last isn't possible here, since the server reads every Concept to write the prompt. A
  copy each person runs themselves is the honest route, so keep the app one self-contained container.
- Decide between hosting for others and each person running their own copy before building sharing further.
- Data protection law exempts purely personal or household use. Hosting other people's data may not be, and brings
  duties such as answering access and deletion requests and reporting breaches. Get proper advice before inviting
  people beyond family and friends.
- Provider data policies apply to whatever is sent: OpenAI keeps abuse-monitoring logs for up to 30 days by default,
  even with response storage off.

### Watching an upgrade

Noted 16 December 2026, when upgrades were built ([ADR 0021](adr/0021-a-step-up-for-every-version-from-28.md)). The
steps run before the server listens, so there is nothing to watch, and requests wait or fail until the port opens. A
third state of the gate, `upgrading`, beside `ready` and `held`, would let the server listen first: the api answers 409
as when held, `GET /api/database` says which step of how many, open to everyone as it says nothing private, and the
web app asks again every few seconds. `/health` would answer not ready meanwhile, or Fly would take a long upgrade for
a healthy app. A small database upgrades in seconds, so it isn't built yet.

How an upgrade starts doesn't change with it: `fly deploy` stops the old machine, which has 30 seconds to finish
writing, and the new one upgrades at startup before it listens. Only one machine can mount the disk, so nothing else
writes meanwhile.
