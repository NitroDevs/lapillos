---
name: Diagrams
parent: Assets
why: See order and flow drawn, and keep the good ones
summary: Flowcharts, sequences and timelines drawn in the text. Save one to keep it, whatever happens to the text.
written: 2026-12-27
model: claude-opus-5-6
also: Mermaid
picture: diagram.webp | A Diagram in the text of a topic
link: can be worked out in | Chatting about a topic
page: docs/using-the-app.md | Using the app
event: 2026-12-24 | Diagrams
---
When order or flow is easier to see than to read, the AI can draw it. You can also ask, in a question or a chat: "show this as a timeline".

```mermaid
flowchart LR
  Ask[Ask for a diagram] --> Look[Look it over]
  Look --> Change[Ask for a change]
  Change --> Look
  Look --> Save[Save as Asset]
```

**Expand diagram** shows it in a larger window. **Save as Asset** keeps a copy with the journey, which stays even if the text is written again.

A chat is the best place to work on one. Go back and forth until it is right, then save only the result.

To keep every diagram as it is written, turn on **Automatically save diagrams as Assets** on the page called **You**. Lapillos draws flowcharts, sequence diagrams and timelines.
