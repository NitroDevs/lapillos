---
name: Backups
parent: Running Lapillos
why: Never lose a journey
summary: Download everything as one file and put it back from the app, or have copies made every day.
written: 2026-12-27
model: claude-opus-5-6
also: Database backup, Restore
picture: backup.webp | The Database backup page
page: docs/backups.md | Copies of the database
next: Recovering when something goes wrong | A scenario: a failed upgrade, a lost disk or a mistake | docs/backups.md, docs/database-versions.md
event: 2026-12-13 | Copies kept elsewhere
---
**Database backup**, in the Menu for admins, downloads one file with everything in it: every journey, every person and every Asset. Keep it somewhere private.

**Putting one back.** Choose the file on the same page. Lapillos checks it and says what it holds before anything changes. Then **Put this backup back** replaces everything, for everyone. What was there before is kept, so a restore can be undone.

**Every day, by itself.** The server can also copy the database to storage such as Cloudflare R2 once a day, and keep the last 14 copies.

Upgrades are looked after too. A new version keeps the database from before it, in case you want to go back.
