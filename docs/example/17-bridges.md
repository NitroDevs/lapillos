---
name: Bridges
parent: The map
why: Find a way from what you know to what you want to know
summary: Name a topic far from your map, and the AI looks for stepping stones that lead there.
written: 2026-12-30
model: claude-opus-5-6
also: Loose topics, Build a bridge
picture: bridge.webp | Build a bridge, with a topic waiting to be joined to the map
page: docs/using-the-app.md | Using the app
next: How a Bridge is found | What the AI is asked, how it is checked, and what it may cost | docs/adr/0016-bridges-to-loose-topics.md, docs/adr/0020-bridges-between-two-concepts.md
event: 2026-12-15 | Bridges to a far topic
event: 2026-12-19 | Bridges between two topics
event: 2026-12-30 | Checks on each step of a Bridge
---
Sometimes you know where you want to go, but not how it connects. Put that topic in **Build a bridge**, in the toolbar, where it waits as a Loose topic. It costs nothing until you ask for a way to it.

**Bridge it** has the AI look for a short chain of topics from your map to that one, each step a phrase that says how one leads to the next. Choose where to start, and how far it may reach: close, middling or far.

A new Bridge is only a suggestion. **Try another** asks for a different way, and **Remove bridge** takes it off the map. Explore any stone on it, and it becomes part of the map. **Write the bridge** explores them all in order.

**Between two topics.** A Bridge can also join two topics you have already explored, by a way the map doesn't show yet.

**Does each step hold?** In a journey that uses Wikipedia, each step has a small mark. An arrow means that one topic's article links to the other's, and a hollow circle that no such link was found. An admin can also turn on a check against the journey's Sources, under **Settings** in the Menu. Then a quotation mark opens the words that support a step, and a question mark says that none were found. That check costs a little more, so it is off to start with.

**Try it here.** A topic called Lapilli is waiting in Build a bridge. They are the small stones a volcano throws out. See what lies between them and an app for learning.
