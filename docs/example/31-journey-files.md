---
name: Journey files
parent: Sharing
why: Take a journey with you, or give it to someone
summary: Export a journey as one file, and import it into any Lapillos, with its text, citations and Assets.
written: 2027-01-01
model: claude-opus-5-6
also: Export, Import
page: docs/using-the-app.md | Using the app
next: How journeys are stored | The database, the file format and how both are upgraded | docs/adr/0001-relational-sqlite-ef-core.md, docs/adr/0002-one-version-for-database-and-journey-files.md, docs/database-versions.md
---
**Export journey**, in the Journey menu of a journey you own, downloads everything in a journey as one file: its topics, text, citations, Cross-links and Assets. Chats stay out of it.

**Import journey**, in the library, opens such a file as a new journey. Nothing is written again, so it costs nothing. The file can come from another Lapillos, or from the same one.

**Export for a repository** makes a file to keep beside a project's code. It leaves out who read what.

The example you are reading comes from files kept with the code of Lapillos. It is brought up to date for each release, and opened in the same way.
