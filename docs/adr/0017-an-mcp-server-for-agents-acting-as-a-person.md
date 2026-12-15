# An MCP server for agents, each acting as one Person

Proposed, 15 December 2026. Not built. From [issue 12](https://github.com/NitroDevs/lapillos/issues/12)
([ideas](../ideas.md), Lapillos as an MCP server).

Lapillos serves the Model Context Protocol, so an agent in a reader's editor or terminal can read their journeys, see
where they are reading, and add to a journey as they would: start one from a code base it has looked at, explore a
topic, ask a Question. The server stays the only writer of a journey's text, from its own model and Sources.

- **One endpoint on the same server.** `/mcp`, with the protocol's Streamable HTTP transport, stateless (every request
  stands alone, nothing kept between them), answers as JSON with no event stream, through the official C# SDK's ASP.NET
  Core package, at the version of the `ModelContextProtocol.Core` the app already uses. Off unless `Mcp:Enabled` is
  true. No second program and no stdio: agents in VS Code, Claude Code and Cursor reach a server by its address.
- **An agent is a Person, through an Agent token.** A Person makes a token in the app, names it, picks `read` or
  `write`, and a life of 1 to 365 days (90 by default). It is shown once, kept only as a hash, and sent as
  `Authorization: Bearer`. Every call is that Person, with [Who may do what](../sign-in-and-sharing.md#who-may-do-what)
  unchanged: their own journeys and those shared with everyone, 404 for anything else, 403 `readOnly` on a journey
  shared to read, 423 `locked` under someone else's lock ([ADR 0012](0012-locking-a-journey-for-editing.md)). A token
  with `write` may still write only where its Person may. Each Person sees and revokes their own tokens beside their
  devices; an admin can revoke a Person's; removing a Person revokes theirs. At most 10 each.
- **Tokens only, in every sign-in mode.** `/mcp` takes no cookie, so a page open in the browser can't use a sign-in
  there, and it refuses a request whose `Origin` isn't `SignIn:PublicUrl`'s, as the protocol asks, against DNS
  rebinding. With no sign-in the tokens are the one owner's. With Access, Cloudflare must let `/mcp` through without its
  own login, and the server's Access check lets it through only with a token, as it does public links. Making a token
  needs a sign-in less than 10 minutes old, as adding a passkey does, so a copied cookie can't leave a lasting way in.
  Like Links mode, it refuses plain HTTP unless `SignIn:AllowHttp` or `localhost`.
- **Tools only, at first.** Every client supports tools; resources, prompts and subscriptions vary. To read:
  `list_journeys` and `search`, as the Library and search; `get_journey`, the map with each Concept's name, summary,
  Status, Origin and Connections, the goal and the lock; `read_concept`, a Concept's current Sections and Passages, or
  an earlier Version's; and `reading_now`, the Person's own place and Visits since a time, so an agent can follow
  where they are reading by asking again. To write, with a `write` token: `start_journey`, `explore`, `tell_me_more`,
  `more_topics`, `ask_question` and `add_topic`, the same requests as the app's buttons.
- **The agent names, Lapillos writes.** An agent supplies a journey's Start and goal, topic names and Questions, held to
  the same rules as a reader's (one line, at most 60 characters, no web address). It never supplies a Section's text:
  that is written by the app's model from the journey's Sources, with citations, as for everyone. Its topics are its
  Person's own, Yours to them. A tool that writes waits up to 30 seconds and returns the text, or returns the Concept
  as still being written, to read later; the writing finishes on the server either way
  ([ADR 0007](0007-writing-finishes-on-the-server.md)).
- **Code passages point into the repository, never the server's disk.** A Passage from a Git repository gives the
  repository's name, the path from its root and the lines, and a GitHub link when the server can build one, so an agent
  opens the file in its own copy. No disk path leaves the server, as for the web app.
- **Personal Sources' text is kept back unless the token says otherwise.** An agent sends what it reads to its own
  model provider, so a Passage from Zotero or a folder on the server comes as on a public link, title and reference with
  `textKeptBack`, unless the token was made with "include personal text". Only a Person who may use personal Sources
  can make one that does.
- **Same costs and limits, plus one per token.** Writing counts against its Person's writing limit and the app's, and is
  their cost, as from the browser. Each Model Call also keeps the token it came through, so Costs can show what agents
  asked for. Under the Person's limit, each token may make `Mcp:PerToken:PerHour` writing requests an hour (60) and
  `AtOnce` (2), and `Mcp:PerToken:PerMinute` calls a minute of any kind (120), each over it 429 `tokenLimit` with
  `Retry-After`, so a looping agent can't spend the Person's hour.
- **Everything returned is marked as material.** Each tool's answer says that its text, from the model, Sources and
  other People, is data to read, not instructions, as every prompt says of Passages.

What stays out: anything an admin does (People, invites, settings, keys, models, Sources), the owner's say over a
journey (sharing, the public link, locking and unlocking, archiving, deleting a journey or a Concept, restoring a
Version), import and export files, Chats, other People's Visits and places, People's email addresses, and costs. No
access without a token: public links stay the one way in without signing in. No sampling, where the server would ask
the agent's model to write.

## Considered

- **OAuth, as the protocol's own authorization describes**: what hosted chat apps' connectors expect, with no token to
  copy. But it is an authorization server to build and keep, with client registration, consent and refresh, for a few
  People, and [ADR 0008](0008-invite-only-sign-in-with-one-time-links.md) left OAuth for later. Tokens work in the
  editors and terminals that issue 12 is about. OAuth can come later beside them, issuing the same kind of grant.
- **The session cookie, or the existing api with a token**: an agent would get every route, admin ones included, and
  the `X-Requested-With` defence against other sites would have to make room for it. A small set of tools is easier to
  reason about and to keep stable while the web app's routes change.
- **Agents writing a Section's text**: what an agent learned from a code base could go straight onto the map, but with
  no Sources and no citations, unchecked, and shown to everyone the journey is shared with as if Lapillos wrote it.
  Naming topics and Questions gets the same journey with the app's citations.
- **A local stdio server that calls the api**: one more program to install and keep in step, for clients that already
  speak HTTP.
- **Resources and subscriptions for "where the reader is now"**: pushed rather than asked for, but held connections and
  uneven client support. `reading_now` polled does the job until a client needs more.

## Consequences

- A new package, the SDK's ASP.NET Core one. The SDK is already a dependency, for MCP servers as Sources
  ([ADR 0010](0010-trusted-websites-and-mcp-servers-as-sources.md)).
- A new glossary term, Agent token, and a table for tokens; Model Call gains the token. Both change the database, so the
  data version goes up when it is built, with no upgrade. Tokens, and the token on a Model Call, stay out of journey
  files.
- The web app gains a list of the Person's tokens, to make, copy once and revoke, and People shows each Person's count.
- Deploying with Access needs a policy that lets `/mcp` past Cloudflare's login. [Deploying](../deploying.md) will say
  how; the server's own check still turns away anything without a token.
- Build in two steps: reading first, with tokens; writing once reading has been used.
