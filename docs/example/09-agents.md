---
name: Agents
parent: Lapillos
why: Letting programs such as Claude Code read and write journeys
summary: Give an agent a token, and it can read your journeys, or build new ones for you to explore.
written: 2027-01-01
model: claude-opus-5-6
also: MCP server
picture: agents.webp | Agent tokens, on the page called You
link: can read and write | Journey files
link: can give dates to | The Timeline
page: docs/mcp-server.md | Lapillos as an MCP server
next: Learning a codebase with an agent | A scenario: an agent maps the code, and you explore the map | docs/mcp-server.md, docs/adr/0017-one-journey-schema-for-import-and-an-mcp-server.md
next: Connecting Claude Code | The settings, the token and a first thing to ask for | docs/mcp-server.md
event: 2026-12-15 | Agents read and write journeys
---
An agent is a program that works for you, such as Claude Code. Lapillos can let one in through MCP, a common way for agents to use other tools, once whoever runs the server turns that on.

**What it can do.** With a token to read, an agent can list, search and read your journeys. With a token to write, it can also start journeys, add topics and text, join topics, add images, PDFs, Diagrams and places, and date what a journey describes.

**Showing where it read something.** An agent can cite a web page by its address, and say whether the words are the page's or its own. Lapillos links to the page but doesn't open it, so check what matters.

**You stay in charge.** An agent acts as you, and can do no more than you can. You make its token on the page called **You**, choose how many days it works, and can revoke it at any time. It reads all of every journey you can open, and says when one is public.

**You can tell who wrote what.** Text from an agent is marked with the name of its token. The text in this journey is an example: an agent wrote it from the documentation, and each card says so.

Writing by an agent doesn't use the app's AI, so it adds nothing to the costs that Lapillos counts.
