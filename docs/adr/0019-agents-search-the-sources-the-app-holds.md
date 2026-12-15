# Agents search the Sources the app holds, and write themselves

Accepted, 15 December 2026. Step 2 of [ADR 0017](0017-one-journey-schema-for-import-and-an-mcp-server.md), which
planned it as asking the app's model to write through an agent. It became search instead.

An agent in Claude Code or Cursor already has its own model, its own tools and, more and more, its own sources: the
repository it sits in, the web, and public services such as the Kentico docs MCP server. It usually writes a journey
better than the in-app model can, with no cost or time limit beyond its user's subscription, and step 1 already lets
it write. What it can't reach are the Sources set up for this app: Plex, read into memory with links built from the
server's identity; a Zotero library, with its key in the app's settings; folders on the server's disk; and trusted MCP
servers an admin set up. To use them directly, it would need the app's setup from its user mid-task, and learn each
service on the spot. So the app becomes the gateway to those Sources, and leaves writing to the agent.

- **Three read-only tools, `list_sources`, `browse_source` and `search_sources`,** behind `Mcp:Sources`, off by
  default, with any token. They call no model and spend nothing, so there is no spend switch, no model-write limit and
  no cost tagging, and no database change.
- **Only what the app holds.** A Source is offered to agents when its manifest says how (`SourceManifest.Agents`):
  Zotero, Plex, folders on the server's disk and trusted MCP servers. Wikipedia, the Kentico docs, public GitHub
  repositories and trusted websites, whose search calls an AI provider, are left out: an agent reaches them with its
  own search, MCP servers or clone, and a server-built citation alone isn't worth offering them. Of code, only folders
  on the server's disk are reached (`AgentReach.Items`), and a search passes that on as `SourceQuery.Reaches`.
- **The Person's grant, as in the app.** A token reaches what its Person may use: with sign-in on, personal Sources and
  folders are admins' unless `Sources:{id}:Everyone` opens them. Personal Sources, and folders, only through a token
  made with `includesPersonal`; without it they are neither listed, browsed nor searched. A grant is to the full text,
  as in the app: there is no grant to answers only, which would bring back the app writing for agents.
- **Never the setup.** An agent gets what a reader gets, never a Source's key, token, path or server address.
  `list_sources` gives each Source's name, what it holds, whether it is personal and explorable, and its limit.
- **Results are Passages in the schema's shape,** each with the link the server builds from its ids, its visibility
  (personal for a personal Source or item) and a `ref`. Without `sources`, a search asks the journey's Sources when
  `journeyId` is given, else the Person's defaults, else every Source the token reaches. `conceptId` scopes it as
  writing that Concept would be: its tie or its nearest tied ancestor's, and the journey's goal. `within` keeps it to
  one item from `browse_source`. `maxCharacters`, 2,000 to 24,000, is shared between the Sources.
- **Citing by ref is optional.** `add_section` and `revise_section` take a Passage as `{ ref, number, visibility? }`,
  which the server fills with what the Source gave. A ref lives an hour, in memory, and only the token that searched
  can use it. The agent may cite a result by its own fields instead, as any Passage: the server builds the link from
  the ids either way, so a ref only saves sending the text back and keeps it as the Source gave it.
- **Limits follow the Source.** The agent does the work, so the only reason to limit a search is what the Source's
  origin can take. Each manifest says how many agent searches a minute the whole app makes of it, and
  `Sources:{id}:Mcp:PerMinute` changes that. Over it, the tool answers 429 `sourceLimit` with `retryAfter`, and counts
  none of the Sources asked. Plex and folders have no limit, as the app searches them in memory or on its own disk;
  Zotero has 20 a minute for the one key the app uses, beside the `Backoff` and `Retry-After` it already honours;
  trusted MCP servers have none unless an admin sets one. Every call still counts in the token's calls a minute.

## Considered

- **Asking the app's model to write for agents** (ADR 0017's step 2): explore, tell me more, ask a question, through
  the journey's Sources and model. A local agent writes better without the cost or the time limits, and search reaches
  the Sources it lacks. Kept in [Ideas](../ideas.md#lapillos-as-an-mcp-server) in case that changes.
- **Public Sources in search too**: one place to search, but the agent reaches them itself, and Wikipedia's or the
  Kentico docs' citations are as good from the agent's own search.
- **A grant to answers only**, for a Source an admin opens to some People without its text: it needs the app's model
  in the middle, and spends.
- **Refs required**: every citation would be exactly the Source's, but an agent couldn't cite what it found by its own
  means, and the server builds links from ids anyway.
- **One limit for all searches**, per token or per hour: it guards the app, but in-memory Sources need none, and Zotero
  needs one for everyone together.

## Consequences

- Agents reach Plex, Zotero and server folders without their setup, and only with personal-text tokens.
- A search of a Concept tied to a Plex item reads that item from Plex, as writing does; other Plex searches stay in
  memory.
- Refs are forgotten on restart, and never outlive the hour.
- The web app shows whether `Mcp:Sources` is on (`/api/me` `mcp.sources`) and says that a personal-text token also
  searches the Person's own Sources.
