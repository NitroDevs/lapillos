# Confluence as a Source

**Designed 15 December 2026, not built.** The plan proposed in
[ADR 0013](adr/0013-confluence-through-its-rest-api-with-an-api-token.md). Facts about Atlassian were read in Atlassian's
own documentation on 15 December 2026 and may change; what wasn't confirmed is listed in [Not checked yet](#not-checked-yet).

A journey could be written from pages on one Confluence Cloud site, such as a team's or a company's, in the spaces the
server's admin names. Like every Source, the server reads Confluence before the model writes and gives the model
numbered passages; the model has no tool. Lapillos only searches and reads: it never creates, changes, comments on or
shares anything in Confluence.

## Why not the trusted MCP servers Source

Atlassian runs a remote MCP server at `https://mcp.atlassian.com/v2/mcp` with tools for Confluence. The trusted MCP
servers Source ([ADR 0010](adr/0010-trusted-websites-and-mcp-servers-as-sources.md)) can't use it as it is:

- **One tool, one argument.** That Source calls one search tool with the search words as its only argument. Every
  Atlassian tool also needs the site's `cloudId`, and Confluence's search tool, `searchConfluence`, takes CQL, not
  plain words. Atlassian's plain-word `search` spans Jira and other apps too, and spends Rovo credits on each call.
- **One search, no read.** A search answers with excerpts. A useful passage needs a second call to read the page,
  `getConfluenceContent`.
- **Bearer only.** It sends a bearer token. A person's Atlassian API token goes as `Basic` with their email address.
- **Public text.** Its text goes into every export, onto public links and to every reader. Confluence pages are
  rarely public.

So Confluence is a Source of its own, as Kentico's documentation is.

## How it signs in

**An Atlassian API token, kept in the settings like every other key.** It needs no browser on the server, no stored
tokens that change, and works the same at home, behind Cloudflare Access and on Fly.

- The token belongs to one Atlassian account, and Lapillos sees what that account sees. A good choice is an account
  that can read only the spaces meant for Lapillos. With the admin's own account, `Sources:Confluence:Spaces` is what
  keeps the rest out.
- A scoped token with only Confluence's read scopes is best. Atlassian's scoped tokens last at most 365 days, so the
  token running out is expected: Confluence answers 401, the Source counts as unreachable, and the log says the token
  was refused, never the token itself.
- A classic token is sent to the site itself (`https://{site}.atlassian.net/wiki/...`). A scoped token is sent to
  `https://api.atlassian.com/ex/confluence/{cloudId}/wiki/...`, with the site's `cloudId`, which the server finds at
  start or takes from `Sources:Confluence:CloudId`.
- Either way the header is `Authorization: Basic base64(email:token)`. The token is never in a link, a log line, an
  error message, an export or a page.

**Through Confluence's REST API, not its MCP server.** Both are Atlassian's, and ADR 0004 allows either. The REST API
takes an ordinary person's API token. The MCP server takes one only if the Atlassian organization's admin has turned on
API token sign-in for it, which is off for many companies, and its tools are newer and changing (the v1 tools move to v2
on 1 March 2027). A second, MCP transport behind the same Source can come later if a site allows tokens there and the
REST API stops serving.

**Not OAuth, for now.** OAuth is Atlassian's default for its MCP server, but:

- it sends the browser back only to `localhost` and domains on Atlassian's list, unless the organization's admin adds
  the server's own address, which a person using a work site usually can't do;
- it means keeping a refresh token in the database and replacing it as it rotates, encrypted. Lapillos keeps no secret
  in the database today.

It is worth building only if a site allows neither kind of token. See [Later](#later).

## Settings

| Setting | What it is |
| --- | --- |
| `Sources:Confluence:Enabled` | `true` to turn it on. Off by default |
| `Sources:Confluence:Site` | The site's address, such as `https://example.atlassian.net`. https, on `atlassian.net` |
| `Sources:Confluence:Email` | The email address of the token's Atlassian account |
| `Sources:Confluence:ApiToken` | The token. A secret: user secrets or the environment, never `appsettings.json` |
| `Sources:Confluence:Spaces` | The space keys it may read, such as `DEV, HANDBOOK`. Required, at most 20. Nothing outside them is searched or read |
| `Sources:Confluence:CloudId` | Only for a scoped token, when the server can't find the site's id at start |
| `Sources:Confluence:Scripted` | `true` for a made-up site that answers without going online, for trying the app and tests |
| `Sources:confluence:Everyone` | `true` to open it to every Person, as for Zotero. Admins only otherwise |

The server won't start if it is enabled with a setting missing or wrong, and it names each one, as for the other
Sources. The start page offers it as **Confluence**, with the spaces' names in `includes`.

## How it reads

Before each piece of text:

1. **One search**, CQL through `GET /wiki/rest/api/search`:
   `type = page AND space in ("DEV","HANDBOOK") AND siteSearch ~ "<the Concept and the reader's question>"`, at most
   5 results. The words are cut to 200 characters and their quotes escaped. The spaces come from the settings, never
   from text.
2. **Up to three pages read**, the best results, through `GET /wiki/api/v2/pages/{id}?body-format=storage`. The page's
   space is checked against the settings again before its text is used.
3. **Passages.** Each page's storage format, which is XHTML, is read as trusted websites' pages are (`WebPageText`):
   macros dropped, the text split at its headings, and the parts that share the most words with the Concept kept. At
   most three passages, each at most 4,000 characters, 12,000 in all, within the Section's share.

The server waits up to 8 seconds, asks at most two questions at once, follows no redirect, and refuses an answer over
2 MB. A 429 counts as `Limited`, anything else that fails as `Unreachable`, and the text is written without it. No
Rovo credits are spent: it doesn't use Atlassian's AI search.

## What a Passage holds

| Field | Confluence |
| --- | --- |
| `Title` | The page's title |
| `Heading` | The page's section, none for its opening |
| `Locator` | The page's version number |
| `ItemKey` | The space key and page id, such as `DEV:123456`, checked as a key and digits |
| `Byline` | The space's name |
| `Handle` | None |
| `Presentation` | Prose |

**Its link** is built by the server from the setting and the item key, never taken from text:
`https://{site}/wiki/spaces/{spaceKey}/pages/{pageId}`, opened in a new tab. The site's host is set in the settings,
so the manifest says `LinksCheckedWhenStored`, as for trusted websites: a link is checked against the site when a
passage is made and again when a journey is imported. A server with another site, or none, keeps the text and drops
the link. Anyone opening the link still needs their own Confluence access to see the page.

## Who sees its text

**It is a personal Source** (`DataKind.Personal`), like Zotero, because the token is one account's view of a private
site:

- **Admins only**, unless `Sources:confluence:Everyone` is `true`. Everyone invited would then read what the token's
  account can read, whether or not they have a Confluence account themselves. That is the admin's choice to make.
- **Exports** ask, as for Zotero: `personalText=false` leaves its text out and marks each passage `textKeptBack`.
- **Public links** never show its text, as for every personal Source.
- **The Chat** about a Concept draws on Sources through the same grant, so a reader who may not use Confluence gets
  none of its text there either.
- **The AI provider** gets its text, as with every Source that gives text. For a company's site, that company's rules
  on sending its documents to AI services apply, and a Gemini free-tier key lets Google use what it is sent
  ([AI providers](ai-providers.md)). The start page says that its text goes to the AI provider.

## Safety

- Its text is treated like Wikipedia's: marked untrusted for the model, no link or markup kept, titles and headings to
  one line with no web address.
- Only two read routes are ever called, on the site's host or `api.atlassian.com`, and nothing that writes. A
  read-only scoped token makes that true at Atlassian's end too.
- [Security](security.md) gains the site and `api.atlassian.com` among the server's outbound requests.
- An Atlassian organization with an IP allowlist must allow the server's address, or every call fails with 403.

## Limits

Each Section costs one search and up to three reads, so a Person at the writing limit of 120 an hour makes at most
480 calls an hour, and the whole app at 300 at most 1,200. Atlassian's REST limits for API tokens aren't published as
a number; a 429 is simply `Limited`. For comparison, a community post quotes Atlassian's MCP server limits on Enterprise
plans as 1,000 calls an hour plus 20 for each user, up to 10,000.

## Build order

1. **The Source with a scripted site.** `ConfluenceSource` and its settings, `Sources:Confluence:Scripted`, tests for
   CQL escaping, the spaces check, the link, the personal rules, export and import. A section in
   [Sources](sources.md). No change to the database: Source ids and item keys are already stored as text.
2. **The live client.** REST with a classic or scoped token, finding the `cloudId`, and the live check, which is the
   admin's: point it at a real site and space, start a journey with Confluence ticked, and see passages that name the
   space and link to the page.
3. **Later, if wanted.** See below.

## Later

- **A journey started from a Confluence page**, as from an item in a code repository, with the page's children as
  related topics.
- **An MCP transport**, through `mcp.atlassian.com/v2/mcp`, for a site that allows tokens there.
- **OAuth**, for a site that allows no tokens: one admin signs in from the settings page, and the refresh token is
  kept encrypted with ASP.NET Core Data Protection. Needs the server's address on the Atlassian organization's list.
- **Several sites**, if one isn't enough.
- **Confluence Data Center**, which has its own REST API and personal access tokens. Atlassian's MCP server is for
  Cloud only.

## Not checked yet

- Whether `siteSearch` in CQL answers the same through an API token as in Confluence's own search, and whether `text ~`
  is better for short Concepts.
- How long the v1 search route stays. Atlassian hasn't announced its end, and v2 has no CQL search.
- Whether a scoped token can call the v1 search route through `api.atlassian.com`.
- How the storage format's macros (panels, code blocks, Jira links) read once their markup is dropped.
- Atlassian's REST limits for API tokens.
