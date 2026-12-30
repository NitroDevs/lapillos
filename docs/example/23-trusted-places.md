---
name: Trusted websites and servers
parent: Sources
why: Draw on places you already trust
summary: A list of websites the AI may search, and MCP servers it may ask, chosen by whoever runs the server.
written: 2026-12-27
model: claude-opus-5-6
also: Trusted websites, Trusted MCP servers
page: docs/sources.md | Sources
page: docs/adr/0010-trusted-websites-and-mcp-servers-as-sources.md | Trusted websites and MCP servers
event: 2026-12-14 | Trusted websites and servers
---
**Trusted websites.** Rather than the whole web, Lapillos searches a short list of sites, such as encyclopedias, museums and science agencies. Whoever runs the server chooses the list. The search finds the pages, then Lapillos reads them itself and gives the AI their words. Text starts a few seconds later, and each search adds about a cent.

**Trusted MCP servers.** A team can offer its own handbook or documentation in the same way, through an MCP server with a search tool. Everyone who uses the app may read what comes from it, so only list servers that suit that.

**Kentico's documentation** is ready made, for people who work with Xperience by Kentico.

Each is one box to tick on the start page, with what it includes listed below.
