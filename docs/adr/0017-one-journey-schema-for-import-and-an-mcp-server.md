# One journey schema, written whole by import and in pieces by agents through an MCP server

Amended by [ADR 0045](0045-a-journey-is-private-or-public.md): nothing in a journey is personal any more, so what is said of
that below is how it was.

Proposed, 15 December 2026. Step 1 built the same day, as [Lapillos as an MCP server](../mcp-server.md) describes, with
the differences under [Built in step 1](#built-in-step-1). From [issue 12](https://github.com/NitroDevs/lapillos/issues/12)
([ideas](../ideas.md), Lapillos as an MCP server). Revised the same day after Sean's review: writing by agents
matters more than reading, the app checks a journey's shape, not whether what it says is true, agents sign in with
tokens to start, and the first step builds the schema, reading and writing together, behind settings. Revised again
after Claude Code's review from the web side ([issue 15](https://github.com/NitroDevs/lapillos/issues/15)): it builds
on Bridges, data version 26, so step 1 takes 27, and the api shapes the web app needs are under
[The api the web app uses](#the-api-the-web-app-uses).

Lapillos serves the Model Context Protocol, so an agent in a reader's editor or terminal can work with their journeys.
Three uses drive it:

1. **An agent builds a journey from its own understanding of a code base**, live, while it talks with its user, who
   watches the map grow and then carries on in the app. The agent can read the whole repository and use its own tools,
   which the in-app model, given a few passages, can't.
2. **A repository ships journeys in its source**: a journey file in the repo, which anyone who wants to understand the
   code base and its Concepts imports and explores.
3. **An agent reads and follows a journey**: where its user is reading, and which files the Passages point to.

## One schema, two ways in

- **A journey and its parts have one published schema**: the journey, Concept, Section, Passage (a citation's
  material), Cross-link, anchor and Asset, as the journey file has them today, Loose topics and Bridges included
  ([ADR 0016](0016-bridges-to-loose-topics.md)), with the visibility below. It is a JSON
  Schema in the repository, versioned with the data version
  ([ADR 0002](0002-one-version-for-database-and-journey-files.md)), and a test fails when it drifts from the server's
  own types. The web app, the docs and agents read the same contract.
- **Import writes a whole journey at once; the MCP server writes the same shapes in pieces, live.** Both go through one
  validator and the same app logic that saves a journey, so a Concept an agent adds is the same record a file's would
  be. Import stays what it is, a journey from a file, and the MCP server is the live way in to the same thing.
- **The app checks structure, not truth.** Hand-written or written by any AI, a journey's content is trusted as its
  author's. What is checked is what the app needs to show it, edit it further and export it again: required fields and
  types; known Origins, Statuses and Sources; ids that refer to something in the journey; one Start, and Connections
  that form a tree, where a Bridge's stones form a chain under its `fromId` and a Loose topic that has joined the map is
  a Concept with its `looseTopicId`; one explored Concept a name; a Section's citation numbers that name its own
  Passages; well-formed anchors and locators; and the size limits. Nothing checks that a sentence is true, that a
  citation supports it, or that cited lines say what the Passage says.
- **Content is still made safe to show, because that is about rendering, not truth.** Text is Markdown with no links,
  images or raw HTML, under the content security policy. A Passage's link is built by its Source from its ids, on the
  hosts that Source names, never taken as given. Only Wikimedia's media are kept. Names, summaries, reasons and labels
  keep the limits in [Security](../security.md#text-from-outside), and a Section is at most 20,000 characters. Later
  prompts give any of it to the app's model fenced as material, never as instructions.
- **Import's validation is brought up to the shared schema.** Today `JourneyImport` checks much of the above, but
  inline, for a whole file in order (a parent before its child), stopping at the first problem. The checks move into the
  shared validator, part by part, so a single Concept or Section can be checked on its own. Both ways in report every
  problem with where it is, as a path in the schema. Import's refusal keeps `message`, the first problem, and adds
  `problems: [{ path, message }]`, so older clients still work. What import already does stays: its own ids, links built
  again, links checked against today's settings, and only Wikimedia's media.
- **Sections get ids.** Today a Section is known only by its Concept and its place. A stable `id` on every Section, in
  the api, in Versions, on public links and in the file, is what `revise_section` and the visibility switch address. A
  Passage stays addressed by its Section's id and its `number`.

## Text an agent writes, and where it says it came from

- **Marked as the agent's, everywhere**, so a reader can tell the app's sourced text from an agent's; this says where
  text came from, not whether it is right. A Concept an agent adds has a new Origin, **Agent**, and belongs to its
  Person as their own topics do, with `readerId` and `reader` as a reader's own topics have them. A Section an agent
  writes records its writer as an agent: the token's name, the model the agent says it is (as the client reports it),
  and the Person. In the api, `model` and `provider` keep their meaning, and `agent: { name, readerId, reader }` stands
  beside them on a Section, on a Version's writers and on a public link's Sections, `null` for the app's model. The
  file carries the same `agent`. The card says "Written by an agent (Claude Code) for
  Ada" where a model's Section says "Written by OpenAI · gpt-…", with its own mark on the map, and the public link
  says the same. The schema carries both, so the export has them and an import keeps them. A file's provenance is the
  file's claim, as a model's name in a file is today.
- **It cites what it says it cites.** An agent's citation, like an imported one, is a Passage as the schema has it: for
  code, the repository, the commit, the path, the lines and their text. It is kept as given once it is well-formed (an
  `owner/repo` or a folder's name, a commit's hash, a path within the repository with no `..`, a range of lines that
  runs forward). Its GitHub link is built from those parts, so it may lead nowhere when the commit was never pushed. An
  anchor is kept the same way.
- **The app carries on from it.** Exploring an agent's topic, Tell me more and Questions are written by the app's model
  as on any Concept, with the agent's Sections as earlier text. Writing afresh writes a Concept's agent Sections with
  the app's model and keeps the agent's as an earlier Version.
- **Public links show it as they show the model's text** (Sean's choice). A public link is turned on per journey, and
  what it holds back is decided per Passage: today, a Passage from a personal Source keeps its title and reference and
  loses its text, while the written text always shows. An agent's Sections show the same way, marked as the agent's.
  The public link switch already warns the owner that the model's text may paraphrase personal Passages; it also says
  so of agent text, which may draw on code and notes the page doesn't show. The public link gains `agentText`, true
  when the journey has an agent's Sections, so the warning names agent text only then, and `personalText` is also true
  when a Passage or Section is marked personal.
- **Visibility is part of the schema, on Passages and on Sections** (Sean's choice), so whoever writes a journey can say
  what stays off a public link, from what they know outside Lapillos. Each is `public` or `personal`:
  - A `personal` Passage keeps its title and reference on a public link and holds back its text (`textKeptBack`),
    exactly as a personal Source's Passage does today.
  - A `personal` Section is left out of a public link altogether, with its Passages.
  - A Passage from a personal Source, such as Zotero or a folder on the server, is always held back, whatever its field
    says: the field can hide more, never show what the Source keeps back. A Passage of a public Source, such as a GitHub
    repository or Wikipedia, follows its field.
  - An agent must give the field on every Passage and Section it writes, with no default, so one that forgets is refused
    rather than leaking or hiding by surprise. Import and export carry it. A file from before the field has none, and
    its Passages and Sections are read as today: public unless their Source is personal. The app's own model writes
    `public`, its Passages following their Source as now.
  - The owner can change either field in the app, and an agent with a `write` token can on the agent's own parts. A
    personal Source's Passage can't be made public (409 `personalSource`), and someone else's lock refuses it (423).
  - Personal parts still count as personal text for an export that leaves out personal text, so a file meant for a
    repository leaves them out.

## How agents reach it

- **One endpoint on the same server.** `/mcp`, with the protocol's Streamable HTTP transport, stateless (every request
  stands alone), answering as JSON with no event stream, through the official C# SDK's ASP.NET Core package at the
  version of the `ModelContextProtocol.Core` the app already uses. No second program and no stdio: agents in VS Code,
  Claude Code and Cursor reach a server by its address.
- **Two switches, both off by default, while it is worked on.** `Mcp:Enabled` turns on `/mcp`, tokens and the read
  tools. `Mcp:Write` turns on the tools that write, as below; while it is off they aren't listed, and a `write` token
  only reads. So reading can stay on while writing is changed, and an admin turns either off with no other change.
  Until the switches go, the tools and the schema may change from one build to the next: agents ask `get_schema`
  rather than keep a copy. Import is not behind them, as it works today and must go on reading every file it reads now.
- **An agent is a Person, through an Agent token** (Sean's choice, to start; OAuth can come beside it later). A
  Person makes a token in the app, names it, and picks `read` or `write` and a life of 1 to 365 days (90 by default).
  It is shown once, kept only as a hash, and sent as `Authorization: Bearer`. Every call is that Person, with
  [Who may do what](../sign-in-and-sharing.md#who-may-do-what) unchanged: their own journeys and those shared with
  everyone, 404 for anything else, 403 `readOnly` on a journey shared to read, 423 `locked` under someone else's lock
  ([ADR 0012](0012-locking-a-journey-for-editing.md)), 409 on a Concept being written. Each Person sees and revokes
  their own tokens beside their devices; an admin can revoke a Person's; removing a Person revokes theirs. At most 10
  each.
- **Tokens only, in every sign-in mode.** `/mcp` takes no cookie, so a page open in the browser can't use a sign-in
  there, and it refuses a request whose `Origin` header isn't `SignIn:PublicUrl`'s, as the protocol asks, against DNS
  rebinding. With no sign-in the tokens are the one owner's. With Access, Cloudflare must let `/mcp` through without its
  own login, and the server's Access check lets it through only with a token, as it does public links. Making a token
  needs a sign-in less than 10 minutes old, as adding a passkey does. Like Links mode, it refuses plain HTTP unless
  `SignIn:AllowHttp` or `localhost`.
- **Tools only, at first**, each taking and giving the schema's shapes. Every client supports tools; resources, prompts
  and subscriptions vary.

## The api the web app uses

Names Claude Code asked for, from the web side, so the client pieces follow without a second round.

- **Tokens**, the Person's own, documented in [Using the app](../using-the-app.md) as the other routes are:
  - `GET /api/me/agent-tokens`: `[{ id, name, access, includesPersonal, createdAt, expiresAt, lastUsedAt }]`, with
    `access` `read` or `write`.
  - `POST /api/me/agent-tokens` with `{ name, access, days, includesPersonal }`: 201 with the token, shown once. 403
    `signInAgain` when the sign-in is over 10 minutes old, as for passkeys, and 409 `tokenLimit` at 10.
  - `DELETE /api/me/agent-tokens/{id}`.
  - Admin: People shows each Person's count, and `DELETE /api/admin/people/{id}/agent-tokens` revokes them all, beside
    the passkeys route.
  - While `Mcp:Enabled` is off, these routes answer 404. `GET /api/me` gains `mcp: { enabled, write }`, so the web app
    shows the token screen only when it is on.
- **Visibility**, owner only: `PUT /api/journeys/{id}/sections/{sectionId}/visibility` and
  `PUT /api/journeys/{id}/sections/{sectionId}/passages/{number}/visibility`, each with `{ visibility }`, refused as
  above.
- **An open journey catches agent writes by asking.** `GET /api/journeys/{id}` sends an `ETag` and answers 304 when
  nothing has changed, and the web app asks every 5 to 10 seconds while its tab is showing. A stream can come later if
  that is too slow.
- **Export for a repository** is `?for=repository` on the export route already there, and since ADR 0045 `?for=commit`.
- **Costs** by token, `byToken` beside `byKind`, can come after step 1.

## What an agent can do

- **Read**, with any token: `list_journeys` and `search`, as the Library and search; `get_journey`, the map;
  `read_concept`, a Concept's current Sections and Passages, or an earlier Version's; `reading_now`, the Person's own
  place and Visits since a time, so an agent can follow where they are reading by asking again; `export_journey`, the
  journey as one file; and `get_schema`.
- **Write the journey's parts**, with a `write` token, costing no call to the app's model: `import_journey` (a whole
  journey, as Import does), `start_journey`, `add_concept`, `add_section`, `add_cross_link`, and `revise_section` and
  `revise_concept` for an agent's own parts, where a new text makes a new Version and the old one is kept. The user can
  have the journey open in the app while the agent adds to it.
- **Ask Lapillos to write**, with a `write` token, the same requests as the app's buttons: `explore`, `tell_me_more`,
  `more_topics`, `ask_question` and `add_topic`. These call the app's model from the journey's Sources, and spend.

## Journeys shipped in a repository

- **The same file, against the same schema**, of whatever data version wrote it, which any later Lapillos imports, as
  imports read every version from 5 on. A newer file than the server is refused, as today.
- **Exporting for a repository leaves out the reader.** A new export choice leaves out Visits, the place to pick up,
  Person ids and Readers' names, and personal Sources' text, and writes the file in a stable order, so committing it
  again shows only what changed.
- **Where it lives is the repository's choice.** The docs will suggest `*.lapillos.json`, with `$schema` naming the
  published schema so editors check it as it is written. Listing a Git Source's journey files in the app to import with
  one click can come later.

## Costs and limits

- Calls to the app's model count against the Person's writing limit and the app's, and are their cost, as from the
  browser. Each Model Call keeps the token it came through, so Costs can show what agents asked for.
- Under the Person's limit, each token may make `Mcp:PerToken:PerHour` requests to the app's model an hour (60) and
  `AtOnce` (2). Every token may make `Mcp:PerToken:PerMinute` calls a minute of any kind (120), agent writes included,
  which cost nothing but take room. Over any of them it is 429 `tokenLimit` with `Retry-After`.
- A journey written in pieces is held to an import's size, 20 MB as a file.

## What stays out

Anything an admin does (People, invites, settings, keys, models, Sources), the owner's say over a journey (sharing, the
public link, locking and unlocking, archiving, deleting a journey or a Concept, restoring a Version), Chats, other
People's Visits and places, People's email addresses, and costs. Personal Sources' text in what an agent reads is kept
back, as on a public link, unless the token was made to include it by a Person who may use personal Sources, since an
agent sends what it reads to its own provider. No access without a token: public links stay the one way in without
signing in. No sampling, where the server would ask the agent's model to write. Each read tool has a test that personal
text stays out without the token's personal option, so no tool, `read_concept` and `reading_now` included, reads it
another way.

## Order

Sean's choice: the schema, reading and writing come together first, expected to need a few rounds, behind the two
switches above.

1. The published schema and the shared validator, with import moved onto it; tokens; the read tools; and the tools
   that write a journey's parts. The export for a repository. Section ids, visibility and its routes, the agent writer,
   and the journey's ETag. Data version 27.
2. Asking the app's model to write through the agent, which spends, behind `Mcp:Write` as well. Became searching the
   Sources the app holds, which spends nothing: see [ADR 0019](0019-agents-search-the-sources-the-app-holds.md).
3. Resources and subscriptions, journey files listed from a Git Source, and OAuth if it is wanted.

### Built in step 1

Step 1 is built as above, with these differences:

- **Answers are a one-event stream.** The SDK's stateless Streamable HTTP answers each request as a server-sent event
  stream holding one message, not as plain JSON. Clients read both, so it stays as the SDK writes it.
- **`set_visibility` is one more write tool**, so an agent can mark one of its own Sections, or one Passage, public or
  personal after writing it, as the owner's routes do.
- **Only the calls a minute are limited.** `Mcp:PerToken:PerHour` and `AtOnce` limit calls to the app's model, which
  come with step 2.
- **The schema is made from the import's types**, so it can't drift from what import reads, and is committed as
  `docs/journey.schema.json`, with a test that it is the same as the app's.

## Considered

- **Only the app's model writes, the agent names topics** (the first draft): every Section cited from the journey's
  Sources, but the agent's grasp of the whole code base and its own tools are lost, and every step spends.
- **The server reading cited lines before it saves** (the second draft): a citation would always show the real code,
  but it judges content, which isn't the app's job, refuses hand-written journeys and those from repositories the
  server doesn't read, and costs a request per citation.
- **Tools of their own for the MCP server, apart from import**: two sets of rules for the same journey, drifting apart.
- **Agent text unmarked, like a reader's own topic**: the reader couldn't tell the app's sourced text from an agent's.
- **OAuth, as the protocol's own authorization describes**: what hosted chat apps' connectors expect, with no token to
  copy. But it is an authorization server to build and keep, with client registration, consent and refresh, for a few
  People, and [ADR 0008](0008-invite-only-sign-in-with-one-time-links.md) left OAuth for later. Tokens work in the
  editors and terminals issue 12 is about. Tokens first, then; OAuth could come later beside them.
- **The session cookie, or the existing api with a token**: an agent would get every route, admin ones included, and
  the `X-Requested-With` defence against other sites would have to make room for it.
- **A local stdio server that calls the api**: one more program to install and keep in step.
- **A second file format for repositories**, such as Markdown with front matter: easier to edit by hand, but two formats
  to keep, and the schema lets an editor check JSON as it is written.

## Consequences

- A new package, the SDK's ASP.NET Core one. The SDK is already a dependency, for MCP servers as Sources
  ([ADR 0010](0010-trusted-websites-and-mcp-servers-as-sources.md)).
- `JourneyImport`'s checks move into a validator shared with the MCP tools, and import reports every problem, not the
  first.
- New glossary terms: Agent token, and Agent among the Origins; a Section's writer can be an agent; Passages and
  Sections have a visibility. The database gains tokens, the token on a Model Call, the agent as a writer and the two
  visibility fields; the journey file and its schema gain the Agent Origin, the agent writer, Section ids and
  visibility. The data version goes to 27 when it is built, with no upgrade. Tokens stay out of journey files.
- The web app gains the Person's tokens, to make, copy once and revoke, People shows each Person's count, the card and
  map mark agent text, the owner can mark a Passage or Section personal or public, the public link switch's warning
  names agent text, and an open journey shows Concepts an agent adds without a reload.
- Deploying with Access needs a policy that lets `/mcp` past Cloudflare's login. [Deploying](../deploying.md) will say
  how; the server's own check still turns away anything without a token.
