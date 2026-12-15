# Lapillos as an MCP server

Agents such as Claude Code or Cursor can read a Person's journeys, and build new ones, through an MCP server at `/mcp`.
An agent that knows a codebase can map it as a journey while it talks with its user, and the user carries on reading
it in the app. The design is [ADR 0017](adr/0017-one-journey-schema-for-import-and-an-mcp-server.md). This is step 1:
it is off by default and may change while it is tried.

## Turning it on

| Setting | What it is |
| --- | --- |
| `Mcp:Enabled` | `true` turns on `/mcp` and the token routes. Off, both answer 404 and the Menu shows no tokens |
| `Mcp:Write` | `true` adds the write tools for write tokens. It does nothing while `Mcp:Enabled` is off |
| `Mcp:PerToken:PerMinute` | The calls a token makes in a minute, 120 if not set, from 1 to 10,000 |

`/api/me` says which are on, as `mcp: { enabled, write }`, so the web app knows what to show.

## Agent tokens

An agent signs in with an agent token that its Person makes for it, and every call is that Person's: it reads and
writes what they may in the app, no more. A token is shown once, when it is made; the server keeps only its hash.

- `GET /api/me/agent-tokens` lists the Person's tokens: `id`, `name`, `access` (`read` or `write`),
  `includesPersonal`, `createdAt`, `expiresAt` and `lastUsedAt` (null until it is used, then kept to the minute).
- `POST /api/me/agent-tokens` with `{ name, access, days, includesPersonal }` makes one and answers it with `token`,
  which starts `lapillos_`. `name` is 1 to 100 characters and marks what the agent writes. `days` is 1 to 365, 90 if
  left out. A Person has 10 tokens at most (409 `tokenLimit`). With sign-in links (`SignIn:Mode` `Links`), a token is made only
  within 10 minutes of signing in (403 `signInAgain`), as a passkey is.
- `DELETE /api/me/agent-tokens/{id}` revokes one.
- An admin revokes all of a Person's tokens with `DELETE /api/admin/people/{id}/agent-tokens`, and People shows each
  Person's count as `agentTokens`. Removing a Person removes their tokens.

`includesPersonal` lets the agent read personal text, as its Person does in the app. Without it, what the agent reads
leaves personal text out, as a public link does:

- a Passage marked personal, or from a personal Source such as Zotero, keeps its title and reference, with its text
  empty and `textKeptBack` true;
- a Section marked personal isn't there at all;
- a search result from a Concept with a personal Section has an empty excerpt;
- an export has no personal text. With the option, only the journey's owner gets personal text in an export.

## Connecting an agent

`/mcp` speaks MCP's Streamable HTTP, stateless, with the token as a bearer token. For Claude Code:

```sh
claude mcp add --transport http lapillos https://lapillos.example.com/mcp \
  --header "Authorization: Bearer lapillos_..."
```

### From this repository

Claude Code, opened in this repository, finds the server in `.mcp.json` at `http://localhost:5180/mcp`, the server
Aspire runs. Under Aspire, `Mcp:Enabled` and `Mcp:Write` are on, unless `Mcp__Enabled` or `Mcp__Write` is set to
`false` before `aspire start`.

1. Start the app with `aspire start`, open http://localhost:5183, and make a write token in the Menu.
2. Put it in `.env` at the repository's root, which git ignores, as `LAPILLOS_MCP_TOKEN=lapillos_...`.
   `.env.example` has the line.
3. Open `claude` in the repository and approve the `lapillos` server the first time it asks.

`.mcp.json` doesn't hold the token: its `headersHelper` runs `node scripts/mcp-headers.mjs`. That script reads the token
from `.env` and gives Claude Code the `Authorization` header each time Claude Code connects. Claude Code doesn't read
`.env` itself, and it keeps variables whose names look like secrets away from a helper, so the token lives in the file.
A token belongs to the database it was made in: make another after switching `Database:Path`, such as to
`data/agent.db` for testing.

#### A first journey

With the server connected, ask the agent for a journey about this repository, for example:

```text
Build a Lapillos journey for me with the lapillos MCP server.

Journey topic: the Lapillos repository.
Focus: the project's overall architecture, mostly on the API side: its key types, services, and design and architectural patterns.

Read the code before you write about it, and cite the files each topic is drawn from. Where two topics depend on each other across branches, join them with a cross-link.

Keep the journey to 50 topics at most, and branch in whichever directions will best help someone understand the repository.

If you aren't sure how best to model these concepts as a journey and its topics, ask me before you start.
```

The agent reads the code, then builds the journey with `start_journey`, `add_concept`, `add_section` and
`add_cross_link`. It appears in the app's Library, where you carry on reading it.

Before the MCP server reads a request, `/mcp` refuses:

| Answer | Code | When |
| --- | --- | --- |
| 404 | | `Mcp:Enabled` is off |
| 409 | `databaseVersionUnsupported` | The database waits for someone to choose what to do with it, as in [Database versions](database-versions.md) |
| 403 | `httpsNeeded` | The request isn't over https, unless `SignIn:AllowHttp` is on or the app is at a local address |
| 403 | `originRefused` | It has an `Origin` other than the app's own, so a web page can't call it with a token it found |
| 401 | `tokenInvalid` | No token, or one that is unknown, revoked, out of date or of a removed Person. With `WWW-Authenticate: Bearer` |
| 429 | `tokenLimit` | The token has made `Mcp:PerToken:PerMinute` calls in the last minute. With `Retry-After: 60` |

Answers come as one-event server-sent event streams, as the MCP SDK writes them, not as plain JSON.

## Tools

A tool that refuses answers an error result whose text is JSON: `{ status, code, message, problems }`, with the status
the api would give, such as 404 `notFound` for a journey the Person can't read, 403 for one shared to read, 423
`locked` under someone else's lock and 409 `conceptBusy` while a Concept is written. `problems` lists every problem a
check found, each with a JSON path and a message.

Reading, with any token:

| Tool | Arguments | What it gives |
| --- | --- | --- |
| `list_journeys` | `whose` (`mine` or `shared`), `subject`, `archived`, `skip`, `take` | The Library, latest first |
| `search` | `query`, `subject` | Concepts across the journeys the Person may read |
| `get_journey` | `journeyId` | The map: Concepts, Connections, Cross-links, Bridges and the lock, without text |
| `read_concept` | `journeyId`, `conceptId`, `version` | A Concept's text, current or an earlier Version, with Section ids, writers and visibility |
| `reading_now` | `journeyId`, `since` | Where the Person reads: their place and their Visits since a time, the last day by default |
| `export_journey` | `journeyId`, `forRepository` | The whole journey as a file. `forRepository` gives the file to commit as `name.lapillos.json` |
| `get_schema` | | The journey JSON Schema, also at [journey.schema.json](journey.schema.json) |

Writing, with a write token while `Mcp:Write` is on. A read token doesn't list these, and calling one is refused with
403 `writeRefused`:

| Tool | Arguments | What it does |
| --- | --- | --- |
| `import_journey` | `journey` | Makes a new journey from a whole file, as Import does |
| `start_journey` | `name`, `sources`, `goal` | Starts a journey with one unexplored Concept |
| `add_concept` | `journeyId`, `parentId`, `name`, `why`, `anchor` | Adds a Concept, marked as an agent's. Refused with 409 `alreadyOnMap`, and the existing id, if the name is on the map |
| `add_section` | `journeyId`, `conceptId`, `section` | Adds a Section, marked as written by the token's agent. The Section and each Passage it cites must give `visibility` |
| `add_cross_link` | `journeyId`, `fromId`, `toId`, `label` | Joins two Concepts. Refused with 409 `alreadyJoined` if they are |
| `revise_section` | `journeyId`, `sectionId`, `section` | Writes one of the agent's own Sections again, as a new Version. Highlights stay with the earlier Version |
| `revise_concept` | `journeyId`, `conceptId`, `name`, `why`, `summary` | Changes a Concept the agent added |
| `set_visibility` | `journeyId`, `sectionId`, `visibility`, `passage` | Marks one of the agent's own Sections, or one Passage, public or personal |

A Section is `{ text, model, visibility, passages, provider }`, and a Passage `{ number, source, title, text,
visibility, heading, locator, itemKey, byline, handle, presentation, retrievedAt }`, in the shapes of the schema. Its
text is checked as an import's is: at most 20,000 characters, with only the links its Sources may have. A Concept has
500 Sections at most. An agent revises only what an agent wrote for the same Person; the app's own text, and other
People's, it leaves as it is. A journey made by `import_journey` is the Person's, and its Concepts aren't marked as an
agent's.

## The journey schema

`docs/journey.schema.json` is made from the types an import reads, and a test checks that it is the same as the app's.
After changing the journey file, write it again with:

```sh
LAPILLOS_WRITE_SCHEMA=1 dotnet test --filter JourneySchemaTests
```

## Not yet

- The limits on calls at once and calls an hour, as for writing in the app.
- OAuth sign-in for agents, in place of tokens.
- Writing that runs the app's model, such as Explore, from an agent.
