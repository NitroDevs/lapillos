# Ideas not built yet

Plans and ideas for Lapillos that are not built, with what was found when they were looked into. Facts about other
services were checked in December 2026 and may have changed. An idea marked **Decided** has an agreed design; the rest
are starting points.

## Sources

### Plex

**Decided** (13 December 2026), and next after code repositories: the reader's Plex library as a Source, both to
complement a Concept ("film noir" cites films in the library) and to explore directly (from Simon & Garfunkel to the
Mamas and the Papas, through the artists in the library). Home only, since the Plex server is on the home network.

- **What is read.** Titles, summaries and metadata (year, genres, cast, collections) only. Never watch history, ratings
  or play counts, and the start page says so. Plex
  [publishes its server's API](https://developer.plex.tv/pms/): library sections, items by `ratingKey`, and search.
- **Settings.** `Sources:Plex:Url` and `Sources:Plex:Token`, and `Sources:Plex:ServerId` only when Plex can't be
  reached at start. The token stays on the server. Its own text counts as the reader's, so an export can leave it out.
- **Links back to Plex, for every item.** Not a setting: every Plex Passage and item links to Plex Web, where the reader
  can press play. The link is built by the server, never taken from text:
  `https://app.plex.tv/desktop#!/server/{machineIdentifier}/details?key=%2Flibrary%2Fmetadata%2F{ratingKey}`. The base is
  fixed in the code. `machineIdentifier` comes from Plex's `/identity` at start (or `Sources:Plex:ServerId`), checked as
  hexadecimal, and `ratingKey` from each result, checked as digits. `app.plex.tv` is the Source's one link host. No
  token goes in the link. The web app opens it in a new tab under a fixed "Open in Plex" label. The Passage's locator is
  its `ratingKey`, and import rebuilds the link from the importing server's own Plex settings, or drops it.
- **Posters** need the token, so they come through a media proxy, `GET /api/media/{source}/{key}`, which fetches the
  image, checks its type and size, and serves it from the app, behind the same checks as the rest of `/api` and with a
  limit of its own. The content security policy stays as it is. Plex Passages are drawn as a `Record`.
- **Not checked yet**: whether the API needs a Plex Pass, its rate limits, how posters behave with Plex's newer
  expiring tokens, and whether an `app.plex.tv` link opens the Plex app on a phone.

### More from code repositories

- **Private GitHub repositories**, with `Sources:Git:Token`, read access to Contents only. GitHub allows 5,000 requests
  an hour with a token, and a private archive's download link lasts five minutes.
- **Other Git hosts, and history or blame**, would need Git in the image or a library such as LibGit2Sharp. Wait for a
  real need: files at one commit cover APIs, features, patterns and dependencies.
- **A deeper public API scan.** Roslyn would give exact C# symbols and references, but is a large dependency. Measure
  what the light scan misses on a real repository first.

### Trusted websites

Text from a short list of trusted sites, through OpenAI's web search with allowed domains (up to 100, subdomains
included). Deferred: it is OpenAI's only, starts text 5 to 10 seconds later, costs a few cents more per Concept, and
gives a URL and title for each citation, not the passage ([ADR 0003](adr/0003-fetch-sources-before-writing.md)).

- Start with cache-only mode (`external_web_access: false`), at most two searches per Concept, and the search in the
  writing call only: reports say structured output empties its citations.
- Keep the list in configuration, with one switch for the group. Accept only https addresses on the list that OpenAI
  reports as consulted. Its citations must be prominent, clickable links.
- A first list: `plato.stanford.edu`, `britannica.com`, `ourworldindata.org`, `quantamagazine.org`, `openstax.org`,
  `nasa.gov`, `noaa.gov`, `usgs.gov`, `si.edu`. Leave out sites where the public can post, whole suffixes such as
  `.edu`, and `nature.com`, which is partly paywalled and blocks OpenAI's fetcher.
- If text starting late is a problem, offer it as a "Check trusted sites" button.
- Time 20 requests before committing to it.

### YouTube

- **A "Search YouTube" link** for the Concept needs no key, quota or terms work.
- **Videos found and played in the app** need a Google Cloud project and key, 100 searches a day by default, a published
  privacy policy and YouTube's terms linked, each video's "made for kids" status, stored data refreshed or deleted within
  30 days, and players of at least 200 by 200 pixels with nothing over them, so in a fixed panel, not on the map. Keep
  YouTube's order; no scores of our own.
- **Transcripts are out**: downloading them needs permission to edit the video. A video can be offered to watch, never
  cited.
- Openverse is not worth adding: its results repeat Wikimedia Commons, and it doesn't verify licences.

### Checking that a citation supports its sentence

After the text arrives, a separate call returns, for each cited sentence, an exact quote from its Passage that supports
it, or none. The server checks the quote is in the Passage and removes citations that fail. About 1.5¢ more per
Concept, and no delay to the text. Still "cited", never "verified": the model judges support.

### Wikipedia's images through the server

The browser loads a Concept's image from Wikimedia, which sees the reader's address. The server could fetch and serve
it instead, as Plex's posters would be.

### The reader's default Sources

The start page could fill its Source tick-boxes from the reader's defaults, with "Make these my defaults". A journey
copies them when it starts, so changing the defaults never changes a journey.

### Markdown with citation keys

A journey exported as Markdown, with `[@citekey]` citations from Zotero's citation keys, ready for notes or a paper
that use the same `.bib` file.

## Exploring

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
  - Its `ChatMessage` rows: when, who spoke (the reader or the model), the text, the model's name, and the cited
    Passages.
  - They are deleted as above. Deleting one Concept, now being built, must take its Chats with it.
- **What it costs.** Each reply is a Model Call of the new kind `RequestKind.Chat`. It is counted at the Concept,
  shown in Costs, and counted against the writing limit like a Question. The input grows with the Chat, so a long Chat
  costs more per message; the 24,000-character cap holds that to about a Concept's worth. Sources add their passages.
- **Adding a Concept from it.** With edit access, select words in a reply, as in a Concept's text, to explore them.
  This makes one naming call, as a Highlight does, that also picks the best parent from the explored Concepts, the
  Concept the Chat is about included. The new Concept joins the map Unexplored under that parent, marked Yours, with a
  new Origin, Chat. It lands where it fits, not under the Concept you chatted at. A note in the panel says where
  ("Added under Tephra") and leads there.

**Second step: a journey started from a Chat.** "Start a journey from here" in a reply's selection menu starts a
journey in the background, with the same Sources, and anchored to a Source's item when the Concept is. A new
`JourneyLink` keeps where it came from. On the map, the Concept shows a small mark that opens the new journey. The new
journey's Start leads back. This needs the library to show such links, so it waits until the first step has been used.

**Third step, on hold: a Concept with no link yet.** Connections always form a tree, and the tree lays out the map. A
Concept with no parent would be a second root, a new kind of map and a new layout. Wait for a real need. A Concept that
fits nowhere can go under the Concept the Chat is about, as the first step does.

**Later, if wanted:** a Person's own export of their Chats, apart from the journey file, which is made to be shared.

### More

- **Archiving journeys**: built. See [Archiving a journey](using-the-app.md#archiving-a-journey).
- **Deleting one Concept**: built. See [Deleting a Concept](using-the-app.md#deleting-a-concept).
- **Searching by meaning**: the first step is built: the model gives a few other names for each Concept, and search
  finds them. See [ADR 0009](adr/0009-search-by-other-names-before-embeddings.md). Embeddings are the next step if
  that isn't enough.
- **More kinds of Asset**: built for Wikipedia's own recordings, films and PDFs, kept as addresses, never files. See
  [Sound, film and documents](using-the-app.md#sound-film-and-documents). Other Sources can give them too.

## AI providers

- **A cheaper model for Related Topics only**, such as Claude Haiku or Gemini Flash-Lite, could about halve the cost
  of a Concept.
- **A provider per journey**, if it is ever asked for. Each Section already records its model.
- **A key per person, entered in the app**, needs sign-in first, and keys stored encrypted, write-only and never shown
  again.
- **Tests against the real providers**, run only when a key is set, never in GitHub Actions unless secrets are added
  on purpose: text streams and stops when cancelled, the Related Topics JSON reads, citations come in the `[n]` form,
  and a wrong key's message doesn't contain the key.
- **Prompt caching** isn't worth it while the fixed instructions are a few hundred tokens. Look again if they grow.

### A daily spend cap

Noted 13 December 2026. Stop writing for the day once the costs recorded for it pass an amount, for the whole app or
for each Person. It would guard money better than counting requests, as the writing limit does, though the costs are
estimates and a call stopped part way may not be counted.

## Hosting

- **Installing it as an app.** An icon and a manifest with 192 and 512 pixel icons give a full-screen app on phones.
  Skip the service worker: offline use is of little value when writing needs a provider, and one app's service worker
  broke its Access sign-in. Access may block the manifest, which then needs loading with credentials. An installed app
  on an iPhone keeps its storage apart from Safari, so it signs in once more. Test Access's sign-in there first.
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
