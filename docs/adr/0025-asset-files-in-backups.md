# Asset files go in the bucket once each, by their hash, and in the downloaded backup with the database

Accepted, 24 December 2026. Issue [#106](https://github.com/NitroDevs/lapillos/issues/106). Builds on
[ADR 0024](0024-diagrams-and-journey-assets.md), which keeps images and PDFs as files beside the database.

The copies in the bucket and the backup an admin downloads held the database alone. Put back on an empty disk, every image
and PDF in it was gone, and nothing said so. A backup has to hold both, from the same moment, without sending up to 200 MB
of unchanged images every day.

- **The same moment, without stopping writes.** An Asset's file never changes once written: it is written before its row
  is saved, and deleted after its row is. So the database is copied first, with `VACUUM INTO` as before, and then the files
  that copy names are read. The one thing that could go wrong is a file deleted in between, so while a backup is being
  made, deletes of files wait and happen after (`AssetStore.HoldDeletes`). The Asset itself is gone at once.
- **In the bucket, each file once, named by its SHA-256** (`lapillos/assets/<sha256>`). Rows already keep the hash, so a
  copy puts only what isn't there. A list beside each copy, `….files.sha256`, says which files it needs, so that a file goes
  once no copy kept needs it. The database is put last: a copy that is there is whole. If a list can't be read, no file is
  deleted.
- **Putting a copy back is the same step as before.** Leave its `.db.gz` as `restore.db.gz` and restart. When the server
  starts it looks for each row's file, gets those it lacks from the bucket by their hash, checks them, and says how many.
  No new setting, tool or list of downloads. It heals a file lost any other way too.
- **The downloaded backup is one tar**, with the compressed database, the list and the files. A plain tar, as images and
  PDFs are compressed already, and the image has `tar` and no `unzip`. `deploy/restore.sh` puts it back from `restore.tar`:
  it unpacks and checks everything beside the database first, then swaps both, in steps that a start cut off anywhere goes
  on from. A copy of the database alone still goes back as `restore.db.gz`.
- **A missing file is said, never dropped quietly**: in the logs when the server starts and when a backup is made, as
  `fileMissing` on the Asset, by title in an export, and as `assetsLeftOut` in the answer to an import. A backup is still
  made without it, as one lost image shouldn't stop the copies of everything else.

Nothing changes in the database or the journey file, so the data version stays.

## Considered

- **One archive a day in the bucket**, as the download is. One kind of backup, and simpler code, but it sends every image
  again each day, and 14 of them could take 2.8 GB of R2's free 10 GB.
- **Files in the database.** One thing to back up, but ADR 0024's reason stands: each upgrade keeps up to three databases on
  a 1 GB disk.
- **Counting on the disk's snapshots.** They hold both, but only on Fly, for 5 days, and in the same account.
- **Streaming the download as it is made**, with no room needed for temporary files. A slow connection would hold deletes
  for as long as it took, and a failure halfway couldn't be said as an error.
