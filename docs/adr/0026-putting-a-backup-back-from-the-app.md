# A backup is put back from the app, by the server starting again in its own process

Accepted, 25 December 2026. Builds on [ADR 0025](0025-asset-files-in-backups.md), which made the downloaded backup whole.

An admin could download a backup from the Menu, but putting one back took access to the disk: `restore.tar` and a restart
on Fly or with Docker, and steps by hand anywhere else. It isn't an everyday thing, but it is the way back when something
breaks, and those who run Lapillos on their own computer need it most.

- **Checked first, beside the database.** The backup is unpacked in `lapillos.db.restoring`, its files checked against
  its list, the database by SQLite and by its migrations, and upgraded to this build's version there. The admin sees what
  it holds before anything changes. A backup that is damaged, newer than the server, doesn't fit on the disk or names no
  admin is refused, and leaves nothing behind.
- **Put in place while nothing has the database open.** Once confirmed, the folder is named `lapillos.db.restore-ready`
  and the server stops and starts again in the same process. Before it opens the database, it moves the one in use aside
  and the backup in. Text being written, what is kept in memory and open connections all end with the old server, so
  nothing writes half to one database and half to the other. It needs nothing outside to start it again, so it works the
  same on Fly, with Docker and with `dotnet run`. A start cut off halfway goes on where it was.
- **Undone the same way.** The database replaced is kept as `lapillos-v<version>-<date>-<time>Z-before-restore.db`, the
  newest three, and the app offers to put it back, with the same check. The Asset files it names stay for as long as it
  does, even when their journeys are deleted, so the undo finds them.
- **Sign-ins don't come back to life.** A backup holds Sessions, sign-in links and invites that may have been ended since.
  They all end, but for the session of the admin who asks, when they are an admin in it. People, their roles, passkeys,
  agent tokens and public links are what the backup says, and the app says so before it is confirmed.

Nothing changes in the database's layout or the journey file, so the data version stays.

## Considered

- **Writing the backup over the open database**, with SQLite's own backup API. No restart, but every request and every text
  being written in the background would have to be found and stopped first, and everything kept in memory cleared. One
  missed would write to the wrong database. Starting again needs the background writing stopped too, but only that: it is
  told to stop, and the server waits for it to end before it opens the backup.
- **Sending a large backup in parts**, as Cloudflare's proxy refuses a request over 100 MB on its smaller plans. `restore.tar`
  on the disk does it already, and it is rare: the app says so when it happens.
- **Ending the process** and leaving it to Fly or Docker to start it again. Nothing does with `dotnet run` or Aspire.
- **Ending agent tokens and public links too.** Safer, but after a real loss everyone would have to make them all again.
- **Deleting Asset files the backup doesn't need.** They count toward the most a server keeps, but the database it replaced
  needs them for the undo.
