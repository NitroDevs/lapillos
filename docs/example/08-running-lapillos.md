---
name: Running Lapillos
parent: Lapillos
why: It is yours to host, on your own computer or a small server
summary: Lapillos is one program with one database. Run it at home, or on a server that you and others sign in to.
written: 2026-12-27
model: claude-opus-5-6
also: Self-hosting
page: README.md | README
page: docs/getting-started.md | Getting started
next: Deploying on Fly behind Cloudflare | Running it on the internet, with sign-in by invite | docs/deploying.md, docs/adr/0016-fly-behind-cloudflares-proxy-with-invite-only-sign-in.md
next: Hosting on a home server | Docker on a home network, and keeping it private | docs/hosting-at-home.md
next: Deploying to another cloud | Extending: what the container needs wherever it runs | docs/deploying.md, docs/hosting-at-home.md, docs/security.md
next: How Lapillos keeps itself secure | Keys, links, files and text that come from outside | docs/security.md
event: 2026-12-15 | The first release
---
Lapillos is made to be run by the people who use it, and its code is public. It is a server, a web app and one database file, and it needs a key for one AI provider.

**On your own computer**, it runs with no sign-in, and everything belongs to you.

**At home**, Docker runs it for everyone on the same network. There is no sign-in in that setup, so keep it off the public internet.

**On the internet**, one small container is enough. Turn sign-in on, and invite the people you choose.

Here is how the pieces fit together:

```mermaid
flowchart LR
  Reader[Your browser] --> Server[Lapillos server]
  Server --> Database[(Database and Asset files)]
  Server --> AI[AI provider]
  Server --> Sources[Sources, such as Wikipedia]
  Agent[Agents, such as Claude Code] --> Server
```

New versions are named by date. A new version upgrades the database when it starts, and keeps the one before beside it. The Menu links to what changed in the version you are using.
