---
name: Citations
parent: Sources
why: See what each sentence rests on
summary: A small number after a sentence opens the passage it draws on, with a link to the original.
written: 2026-12-28
model: gpt-6
writer: Codex
picture: citation.webp | A citation open, with the passage it draws on
page: docs/using-the-app.md | Using the app
page: docs/adr/0030-check-citations-after-the-text-is-saved.md | Checking citations
next: How the AI is kept to its Sources | Why passages are fetched first, and what the writer is told | docs/adr/0003-fetch-sources-before-writing.md, docs/adr/0030-check-citations-after-the-text-is-saved.md
event: 2026-12-28 | Citations can be checked
---
In a journey with Sources, a small number after a sentence is a citation. Select it to see the part of the passage closest to that sentence, and follow the link to read the original. The **Sources** tab lists them all.

The AI can cite only what it was given. Lapillos removes any number that doesn't belong to a passage it handed over.

**Checking.** A citation says which passage a sentence draws on, not that the passage says so. Whoever runs the server can turn on a check. A second look then asks for the exact words that support each sentence, and takes out the citations that have none. It costs a little more, so it is off unless turned on.

Even then a model is the judge. For anything you plan to rely on, open the citation and read it.

If a check removes a citation while you read, the remaining citations are numbered again. A picture that loses its supporting passage can disappear too.
