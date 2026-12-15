# Confluence is a personal Source read through its REST API with an API token

Proposed, 15 December 2026. Designed in [Confluence as a Source](../confluence-source.md), not built yet.

Pages from one Confluence Cloud site, in the spaces the admin names, become a Source of their own, compiled into the
server as every Source is ([ADR 0004](0004-sources-compiled-into-the-server.md)).

- **A Source of its own, not a trusted MCP server.** Atlassian's MCP tools all need a site id, its Confluence search
  takes CQL, a page needs a second call to read, and a trusted MCP server's text is public. None of that fits one search
  tool with one argument ([ADR 0010](0010-trusted-websites-and-mcp-servers-as-sources.md)).
- **Its REST API, not its MCP server.** The REST API takes any person's API token. Atlassian's MCP server takes one only
  if the Atlassian organization's admin allows it, and its tools are still changing. An MCP transport can be added behind
  the same Source later.
- **An API token in the settings, not OAuth.** It needs no browser on the server and no secret in the database, and works
  in every way Lapillos is hosted. OAuth's redirects go only to addresses on Atlassian's list, and its refresh tokens
  would be the first secret Lapillos stores and rotates.
- **Only the spaces in the settings.** Every search names them, and every page read is checked against them again.
- **Personal.** The token is one account's view of a private site. So its text is for admins unless
  `Sources:confluence:Everyone` opens it, an export may leave it out, and a public link never shows it.
- **Links built by the server** from the site in the settings and the page's space and id, checked against the settings
  when made and when imported.

## Considered

- **Atlassian's MCP server as a trusted MCP server**, by giving that Source more arguments and Basic tokens: it would
  still treat the text as public, and still need an admin's switch at Atlassian.
- **Atlassian's MCP server, with OAuth, from the settings page**: the usual way for Atlassian, but it needs the server's
  address on the organization's list and encrypted, rotating tokens in the database.
- **Atlassian's plain-word `search` tool**: searches Jira and other apps too, and spends Rovo credits on every call.

## Consequences

- A token runs out (a scoped one within 365 days) and the Source then stops, with a log line saying the token was
  refused. Replacing it is the admin's.
- Confluence's text goes to the AI provider. For a company's site, its rules on AI services apply.
- Confluence Data Center isn't covered.
