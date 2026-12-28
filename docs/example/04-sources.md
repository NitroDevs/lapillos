---
name: Sources
parent: Lapillos
why: What the text is written from, and how to check it
summary: Choose what a journey is written from, such as Wikipedia, your own library or sites you trust.
written: 2026-12-28
model: gpt-6
writer: Codex
also: References
picture: sources.webp | The Sources tab, with what a topic was written from
page: docs/sources.md | Sources
next: Writing a Source of your own | Extending the app: a class that finds passages for the writer | docs/sources.md, docs/adr/0004-sources-compiled-into-the-server.md, docs/adr/0003-fetch-sources-before-writing.md, docs/development.md
next: Studying from your own papers | A scenario: a journey that cites the articles you collected | docs/sources.md
---
Left alone, the AI writes from what it knows. Open **Sources for writing** and tick a **Source**, and Lapillos looks the topic up there first, gives the AI the passages it found, and asks it to cite them.

The start page offers the Sources your server has turned on:

- **Wikipedia**, which can also bring pictures, recordings and films.
- **Your own libraries**: Zotero for papers and books, Plex for films and music.
- **Trusted websites** and **trusted MCP servers**, from lists that whoever runs the server chooses.
- **Code repositories**, to explain a project from its own files.
- **Films and TV**, from open data.

A journey can use several at once. **Make these my defaults** ticks the same ones for you next time.

If a Source is slow or can't be reached, the text is written without it, and the last line of the card says so. The **Sources** tab on a card lists everything the text cites.
