# An MCP server for agents, each acting as one Person, that can write journeys too

Proposed, 15 December 2026. Not built. From [issue 12](https://github.com/NitroDevs/lapillos/issues/12)
([ideas](../ideas.md), Lapillos as an MCP server). Revised the same day after Sean's review: writing by agents matters
more in the long run than reading.

Lapillos serves the Model Context Protocol, so an agent in a reader's editor or terminal can work with their journeys.
Three uses drive it:

1. **An agent builds a journey from its own understanding of a code base**, live, while it talks with its user, who
   watches the map grow and then carries on in the app. The agent can read the whole repository and use its own tools,
   which the in-app model, given a few passages, can't.
2. **A repository ships journeys in its source**: a journey file in the repo, which anyone who wants to understand the
   code base and its Concepts imports and explores.
3. **An agent reads and follows a journey**: where its user is reading, and which files the Passages point to.

So, unlike the first draft, the app's model is no longer the only writer of a journey's text. Agents write too, marked
as theirs, citing the code at a commit the server can check.

## How agents reach it

- **One endpoint on the same server.** `/mcp`, with the protocol's Streamable HTTP transport, stateless (every request
  stands alone), answering as JSON with no event stream, through the official C# SDK's ASP.NET Core package at the
  version of the `ModelContextProtocol.Core` the app already uses. Off unless `Mcp:Enabled` is true. No second program
  and no stdio: agents in VS Code, Claude Code and Cursor reach a server by its address.
- **An agent is a Person, through an Agent token** (open, see Considered: OAuth may come instead or beside). A Person
  makes a token in the app, names it, and picks `read` or `write` and a life of 1 to 365 days (90 by default). It is
  shown once, kept only as a hash, and sent as `Authorization: Bearer`. Every call is that Person, with
  [Who may do what](../sign-in-and-sharing.md#who-may-do-what) unchanged: their own journeys and those shared with
  everyone, 404 for anything else, 403 `readOnly` on a journey shared to read, 423 `locked` under someone else's lock
  ([ADR 0012](0012-locking-a-journey-for-editing.md)). Each Person sees and revokes their own tokens beside their
  devices; an admin can revoke a Person's; removing a Person revokes theirs. At most 10 each.
- **Tokens only, in every sign-in mode.** `/mcp` takes no cookie, so a page open in the browser can't use a sign-in
  there, and it refuses a request whose `Origin` header isn't `SignIn:PublicUrl`'s, as the protocol asks, against DNS
  rebinding. With no sign-in the tokens are the one owner's. With Access, Cloudflare must let `/mcp` through without its
  own login, and the server's Access check lets it through only with a token, as it does public links. Making a token
  needs a sign-in less than 10 minutes old, as adding a passkey does. Like Links mode, it refuses plain HTTP unless
  `SignIn:AllowHttp` or `localhost`.
- **Tools only, at first.** Every client supports tools; resources, prompts and subscriptions vary.

## What an agent can do

- **Read**, with any token: `list_journeys` and `search`, as the Library and search; `get_journey`, the map with each
  Concept's name, summary, Status, Origin and Connections, the goal and the lock; `read_concept`, a Concept's current
  Sections and Passages, or an earlier Version's; `reading_now`, the Person's own place and Visits since a time, so an
  agent can follow where they are reading by asking again; and `export_journey`, the journey file.
- **Write a journey itself**, with a `write` token, costing no call to the app's model: `start_journey` (a Start, a goal
  and the Sources the journey will use in the app), `add_concept` (a name, a summary, a reason, its parent, and
  optionally its first Section and an anchor to a repository item), `add_section` (a heading and text under an
  existing Concept), `add_cross_link` (two Concepts and a label) and `import_journey` (a journey file, as Import does).
  The user can have the journey open in the app while the agent adds to it.
- **Ask Lapillos to write**, with a `write` token, the same requests as the app's buttons: `explore`, `tell_me_more`,
  `more_topics`, `ask_question` and `add_topic`. These call the app's model from the journey's Sources, and spend.

## Text an agent writes

- **Marked as the agent's, everywhere.** A Concept an agent adds has a new Origin, **Agent**, and belongs to its Person
  as their own topics do. A Section an agent writes records its writer as an agent: the token's name, the model the
  agent says it is (unchecked, as the client reports it), and the Person. The card says "Written by an agent (Claude
  Code) for Ada" where a model's Section says "Written by OpenAI · gpt-…", with its own mark on the map, and the
  public link says the same. The export carries both, and an import keeps them. A file's provenance is the file's
  claim, as a model's name in a file is today: an import never makes an agent's text look like Lapillos's own.
- **Held to the same rules as all text.** Markdown with no links, images or raw HTML, rendered as the model's is, under
  the content security policy. A Section is at most 20,000 characters; names, summaries, reasons and labels have the
  limits in [Security](../security.md#text-from-outside). Later prompts give agent text to the app's model fenced as
  material, never as instructions, as Passages are.
- **It cites code at a commit the server can check.** A citation names a repository the server reads, a commit, a path
  and lines. The server reads those lines itself and makes the Passage from what it read, with the locator, byline and
  GitHub link a code Passage has today, so a citation always shows the real code at that commit and never what the
  agent says is there. A GitHub repository in `Sources:Git` is read at any pushed commit; a folder on the server only
  at the commit and files its last scan saw. A citation the server can't check (an unknown repository, a commit not
  pushed, lines past the file's end) refuses the write, saying which and why, so the agent fixes it or writes the
  sentence without it. An anchor is checked the same way. Citing anything other than code, such as a web page, waits.
- **The app carries on from it.** Exploring an agent's topic, Tell me more and Questions are written by the app's model
  as on any Concept, with the agent's Sections as earlier text. Writing afresh writes a Concept's agent Sections with
  the app's model and keeps the agent's as an earlier Version.
- **Public links treat it as the model's text.** A public link shows an agent's Sections, with Passages from personal
  Sources kept back as for every Section. While any agent text is in the journey, the public-link switch says, as for
  personal Passages today, that the agent may have drawn on code and notes the page doesn't show. A local folder's
  Passages are personal; a GitHub repository's are public.

## Journeys shipped in a repository

- **The same file as an export**, of whatever data version wrote it, which any later Lapillos imports, as imports read
  every version from 5 on. A newer file than the server is refused, as today. No second format.
- **Exporting for a repository leaves out the reader.** A new export choice leaves out Visits, the place to pick up,
  Person ids and Readers' names, and personal Sources' text, and writes the file with a stable order, so committing it
  again shows only what changed.
- **Imported as untrusted, as every file is.** Names and text are checked as above, links are checked against today's
  settings, only Wikimedia's media are kept, and the importing server makes its own ids. Passages keep the text in the
  file, as imports do today: the server that imports may not read that repository. Their GitHub links still point at the
  commit, so they stay true as the code moves on.
- **Where it lives is the repository's choice.** The docs will suggest `*.lapillos.json`, so an agent can find them.
  Listing a Git Source's journey files in the app to import with one click can come later.

## Costs and limits

- Calls to the app's model count against the Person's writing limit and the app's, and are their cost, as from the
  browser. Each Model Call keeps the token it came through, so Costs can show what agents asked for.
- Under the Person's limit, each token may make `Mcp:PerToken:PerHour` requests to the app's model an hour (60) and
  `AtOnce` (2). Every token may make `Mcp:PerToken:PerMinute` calls a minute of any kind (120), agent writes included,
  which cost nothing but take room. Over any of them it is 429 `tokenLimit` with `Retry-After`.
- A journey an agent writes is held to an import's size, 20 MB as a file.

## What stays out

Anything an admin does (People, invites, settings, keys, models, Sources), the owner's say over a journey (sharing, the
public link, locking and unlocking, archiving, deleting a journey or a Concept, restoring a Version), Chats, other
People's Visits and places, People's email addresses, and costs. Personal Sources' text in what an agent reads is kept
back, as on a public link, unless the token was made to include it by a Person who may use personal Sources, since an
agent sends what it reads to its own provider. No access without a token: public links stay the one way in without
signing in. No sampling, where the server would ask the agent's model to write.

## Order

Writing moves up. Reading alone gives an agent little, and an agent's own writing costs the app nothing:

1. Tokens, the read tools, `export_journey` and `import_journey`, the export for a repository, and agents writing
   journeys with checked code citations.
2. Asking the app's model to write through the agent, which spends.
3. Resources and subscriptions, journey files listed from a Git Source, and OAuth if it is wanted.

## Considered

- **Only the app's model writes, the agent names topics** (the first draft): every Section cited from the journey's
  Sources and the same everywhere, but the agent's grasp of the whole code base and its own tools are lost, and every
  step spends.
- **Agent citations as the agent sends them**: simpler, but a citation would show whatever the agent typed. Reading the
  lines at the commit costs a request and makes it true.
- **Agent text unmarked, like a reader's own topic**: the reader couldn't tell the app's sourced text from an agent's.
- **OAuth, as the protocol's own authorization describes**: what hosted chat apps' connectors expect, with no token to
  copy. But it is an authorization server to build and keep, with client registration, consent and refresh, for a few
  People, and [ADR 0008](0008-invite-only-sign-in-with-one-time-links.md) left OAuth for later. Tokens work in the
  editors and terminals issue 12 is about. Still open: OAuth could come later beside tokens.
- **The session cookie, or the existing api with a token**: an agent would get every route, admin ones included, and
  the `X-Requested-With` defence against other sites would have to make room for it.
- **A local stdio server that calls the api**: one more program to install and keep in step.
- **A second file format for repositories**, such as Markdown with front matter: easier to edit by hand, but two formats
  to keep, and an agent writes JSON as easily.

## Consequences

- A new package, the SDK's ASP.NET Core one. The SDK is already a dependency, for MCP servers as Sources
  ([ADR 0010](0010-trusted-websites-and-mcp-servers-as-sources.md)).
- New glossary terms: Agent token, and Agent among the Origins; a Section's writer can be an agent. The database gains
  tokens, the token on a Model Call and the agent as a writer; the journey file gains the Agent Origin and the writer.
  The data version goes up when it is built, with no upgrade. Tokens stay out of journey files.
- The server reads files from GitHub at commits it hasn't indexed, one file at a time, for agents' citations.
- The web app gains the Person's tokens, to make, copy once and revoke, People shows each Person's count, the card and
  map mark agent text, and an open journey shows Concepts an agent adds without a reload.
- Deploying with Access needs a policy that lets `/mcp` past Cloudflare's login. [Deploying](../deploying.md) will say
  how; the server's own check still turns away anything without a token.
