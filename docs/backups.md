# Copies of the database

The server can keep copies of the database, and of the images and PDFs in its journeys, somewhere else, in storage that
speaks S3's API, such as Cloudflare R2, so that losing the disk it runs on loses no more than a day. It is off unless
`Backup__Enabled` is `true`. It works the same on Fly and at home.

Once a day it makes a copy with SQLite's `VACUUM INTO`, which writes the database as it stood at one moment while the
server goes on writing, checks that SQLite reads the copy back whole, compresses it, and puts it in the bucket as
`lapillos/lapillos-<date>-<time>Z.db.gz`, in UTC. It keeps the newest 14 and deletes older ones. It counts the day from
the newest copy in the bucket, so restarting the server doesn't make one each time. The first look at the bucket is a
minute after the server starts. A copy that fails is tried again an hour later. The logs (`fly logs`, or
`docker compose logs` at home) say each copy made and each failure, with the storage's reason, such as `AccessDenied`.

The files of journeys' [Assets](using-the-app.md#assets), the images and PDFs readers and agents supply, are in a folder
beside the database, `lapillos-assets`. Each goes in the bucket once, as `lapillos/assets/<the SHA-256 of its bytes>`,
however many copies need it, so a copy sends only what is new ([ADR 0025](adr/0025-asset-files-in-backups.md)). Beside
each copy, `lapillos-<date>-<time>Z.files.sha256` lists the files it needs. The database goes in last, so a copy that is
there has all its files there, and one that was cut off leaves the copies before it whole. A file goes from the bucket
once no copy kept needs it. The files are those the database had at the moment it was copied: one deleted while a copy
is being made stays until the copy is done. A file that is missing or damaged on the server's own disk doesn't stop the
copy: the logs name it.

A copy holds every journey and the email address or name of each reader on them. R2 keeps it encrypted on its disks.
Anyone with the bucket's key can read it.

| Setting | What it is |
| --- | --- |
| `Backup__Enabled` | `true` to make copies. The server won't start with it on and any setting below missing |
| `Backup__Endpoint` | The storage's S3 address. For R2, `https://<account id>.r2.cloudflarestorage.com` |
| `Backup__Bucket` | The bucket's name |
| `Backup__AccessKeyId`, `Backup__SecretAccessKey` | The bucket's API token. The secret access key is a secret |
| `Backup__Region` | Optional. `auto`, which is all R2 has. Another storage may need its own |
| `Backup__Prefix` | Optional. The folder in the bucket, if not `lapillos/`. Nothing else in it is deleted |
| `Backup__Every` | Optional. How often, if not `1.00:00:00`, a day. At least `01:00:00` |
| `Backup__Keep` | Optional. How many copies to keep, if not 14 |

A database of a few megabytes, copied daily, is far inside R2's free allowance of 10 GB stored a month. The Asset files
add at most `Assets:TotalMegabytes` (200 MB), and those deleted from journeys in the last 14 days. Making a copy lists
the bucket and puts two files and any new Asset files, a deleted Asset adds a read of each copy's list, and deleting is
free. R2 charges nothing to download a copy.

## Setting it up

These steps are yours, in your Cloudflare account. Nothing here has been tried against R2 itself yet.

1. **Bucket.** In the Cloudflare dashboard, open R2 object storage, and create a bucket, such as `lapillos-backups`. Leave
   it private, with no public access. Note your account ID, shown on the R2 overview page.
2. **Token.** On the R2 overview page, next to API Tokens, choose Manage, then create an Account API token with the
   permission Object Read & Write, for that one bucket only. Copy the Access Key ID and the Secret Access Key at once:
   the dashboard doesn't show the secret again.
3. **Settings.** On Fly:

   ```powershell
   fly secrets set Backup__Enabled=true Backup__Endpoint=https://<account id>.r2.cloudflarestorage.com `
     Backup__Bucket=lapillos-backups Backup__AccessKeyId=<access key id> Backup__SecretAccessKey=<secret access key>
   ```

   Setting secrets restarts the machine. At home, put the same five settings in `.env`, then
   `docker compose up --detach`.
4. **Check it.** A minute or two later, the logs say `Copied the database to lapillos-backups/lapillos/...`, and the
   bucket shows the file. If the logs say the storage refused, check the token's bucket and the account ID in the
   address.

If the logs say an old copy couldn't be deleted, the token can't delete. The copies are still made, so either give the
token Object Read & Write again, or let R2 delete them: in the bucket's Settings, under Object Lifecycle Rules, add a
rule for the prefix `lapillos/lapillos-` that deletes objects after 14 days. Not `lapillos/`: that would delete Asset files
the copies still need, 14 days after each was first put. The server would put those it still has again with its next copy.
A rule can't tell which Asset files are still needed, so only a token that can delete clears those of deleted Assets.

## Downloading a backup from the app

An admin can download a backup at any time, such as before an upgrade, from **Database backup** in the Menu (`/backup`), with no
access to the computer Lapillos runs on and no storage set up. It is one file with everything: the database, made as the
copies in the bucket are (written with `VACUUM INTO` while the server goes on writing, checked by SQLite, and compressed
with gzip), and the files of journeys' Assets from the same moment. It is a tar file, named for the database, the data
version and when it was made, in UTC, such as `lapillos-v34-20261224-041502Z.tar`. The copies in the bucket go on as they
were, on their own schedule.

In it are `lapillos.db.gz`; `assets.sha256`, which lists the Asset files as `sha256sum` does; and each file, as
`assets/<journey>/<Asset>`. A file that is missing or damaged on the server is left out, and the logs name it.

A backup holds every Person, with their names and email addresses, and every journey, private ones too. Keep it
somewhere only you can open. The server logs the id of the admin who downloaded each one.

The server makes it in its folder for temporary files, which needs free space about the size of the database and the
Asset files for a moment, and deletes it once it has been sent, or the download is cancelled or fails. One left there by
a server that was killed meanwhile is deleted by the first backup or copy made a day later. Neither the backup nor a
refusal is kept by the browser. A backup that can't be made, such as with the disk full, says so in the app, and the
logs say why. One that SQLite can't read back whole isn't downloaded: the database itself may then be damaged, so keep
the newest backup you have before you upgrade.

While the server waits for a database it can't use, there is nothing to back up here: its page offers that database to
download instead, as in [Database versions](database-versions.md).

| Request | What it does |
| --- | --- |
| `GET /api/admin/database/backup` | The backup, as `application/x-tar`. Admins only: `403` with `adminOnly` for a reader. `500` with `backupFailed`, or `backupFailedCheck` for a copy SQLite couldn't read back, with a message to show |

## Putting one back from the app

An admin puts a backup back from **Database backup** in the Menu, wherever Lapillos runs: on Fly, with Docker, or with
`dotnet run`. **Choose a backup** takes a `.tar` downloaded there, a `.db.gz` from the bucket or from an older Lapillos, or
a `.db` on its own. The server unpacks it beside the database and the Asset files, checks it, upgrades it to the version it reads, and says
how many journeys and People it holds, when a journey in it last changed, and how many images and PDFs are neither in it
nor on the server. Nothing has changed yet.

**Put this backup back** then replaces everything, for everyone. The server starts again by itself, which takes a few
seconds, or up to half a minute while someone's text is being written, which is lost. Everyone else signs in again, and
invites not yet used end. People, what they may do, passkeys, agent tokens, public links and the Public list are as they were
in the backup: take away again any you had removed since.

The database it replaced is kept beside the new one, as `lapillos-v36-20261225-041502Z-before-restore.db`, and listed in
the same page: **Put it back** undoes a restore, with the same check. The newest three are kept, or as many as
`Database__KeepBeforeUpgrade` says. An image or PDF one of them names stays on the disk, even when its journey is deleted, so
that an undo finds it, and goes with the last database that names it. Until then it counts toward `Assets__TotalMegabytes`.

A backup that is damaged, was made by a newer Lapillos, names no admin or none who could sign in, or would leave less than
64 MB free on the disk is refused, and leaves nothing behind.

A proxy in front of Lapillos may limit how much one request sends: Cloudflare's takes 100 MB on its Free and Pro plans. Put a
larger backup back with `restore.tar`, as below, or send the `.db.gz` inside it when the images and PDFs are still on the server. When the server waits for a database it can't use, rename that one on its page first,
then put a backup back from the new one. When Lapillos doesn't start at all, use the steps below.

| Request | What it does |
| --- | --- |
| `POST /api/admin/database/restore` | Checks the backup sent as the body. Returns its `id` and what it holds. `422` with `restoreRefused` and a message when it can't be put back |
| `GET /api/admin/database/restore` | The databases restores replaced, newest first |
| `DELETE /api/admin/database/restore/{id}` | Drops a backup that was checked and isn't wanted. `204`, also when it isn't there |
| `POST /api/admin/database/restore/replaced` | Checks one of those, given its `name`, as above |
| `POST /api/admin/database/restore/{id}` | Puts back the one checked last. `202`, and the server starts again. `GET /api/database` then has the `id` under `restored`, with `done` `false` if it couldn't be put in place |

They are for admins only. The reasons are in [ADR 0027](adr/0027-putting-a-backup-back-from-the-app.md).

## Putting a copy back on the disk

When the server starts, it puts back what is left in the database's folder, before it opens the database:

| Left as | What it is | What is put back |
| --- | --- | --- |
| `restore.tar` | A backup downloaded from the app | The database and the Asset files, both |
| `restore.db.gz`, or `restore.db` | A copy of the database from the bucket, or from a backup made before backups held files | The database. With the bucket's settings on, the server then gets the Asset files it lacks from the bucket |

What is replaced is kept beside it, as `lapillos.db.before-restore` and `lapillos-assets.before-restore`, until the next
time something is put back: delete them once all is well if the disk is small. Everything is unpacked and checked first,
so a backup that is damaged, or doesn't fit on the disk, changes nothing. Leave only one at a time: more than one is
refused. A copy made by a version of Lapillos that stored journeys differently can't be used by this one: the server
leaves it as it is and waits for you to delete it or rename it, as in [Database versions](database-versions.md). No
copies are made while it waits.

1. Use a backup downloaded from the app, or download the copy you want from the bucket, in the dashboard: only the
   `.db.gz` file, not its list or the files under `assets/`.
2. On Fly, put it on the disk and restart:

   ```powershell
   fly ssh sftp shell
   put lapillos-v34-20261224-041502Z.tar /data/restore.tar
   ```

   or, for a copy from the bucket, `put lapillos-20261213-045254Z.db.gz /data/restore.db.gz`. A backup needs room on the
   disk for itself, its files unpacked and the ones it replaces, about three times the Asset files: Fly's 1 GB holds that
   with the 200 MB a server keeps unless set otherwise.

   Leave the sftp shell with Ctrl+D, then run `fly apps restart <your-app-name>`. At home:

   ```bash
   docker compose cp lapillos-v34-20261224-041502Z.tar lapillos:/data/restore.tar
   docker compose restart
   ```

3. The logs say `Put back the database and the Asset files from restore.tar`, or `Put back the database from
   restore.db.gz`. If they say it couldn't be put back, everything is as it was.
4. After a copy from the bucket, the logs say how many Asset files the server got from there. It takes the settings in
   [Setting it up](#setting-it-up), which a new server needs first.

Whenever the server starts, it checks that the file of every image and PDF in its journeys is there. If some aren't, as
after a copy of the database was put back with no bucket to get the files from, the logs say how many `Asset files … are
missing`, and which. The journeys still open, each such Asset says `fileMissing`, and an export goes without its file, by
name. Put back a backup that holds both, or the files themselves, by their path in the log.

What is left in the folder is put back by the container's start, on Fly and with Docker. Lapillos started another way, such
as with Aspire or `dotnet run`, doesn't look for it. If it starts, put the backup back from the app. If not, stop it, then unpack the backup in a folder of its own and
check it, so that a damaged one never touches the database:

```bash
mkdir data/restored && tar -xf lapillos-v34-20261224-041502Z.tar -C data/restored
gunzip data/restored/lapillos.db.gz
sqlite3 data/restored/lapillos.db "PRAGMA integrity_check"
(cd data/restored/assets && shasum -a 256 -c ../assets.sha256)
```

Only if each finished without an error, the database's check says `ok` and every file's says `OK`, move the database with
its `-wal` and `-shm` files, and the folder `data/lapillos-assets`, aside, move `data/restored/lapillos.db` and
`data/restored/assets` to their names, and start the server again. A backup with no Asset files has no `assets` folder and
an empty list.

## Putting everything back from a Fly snapshot

A snapshot of the Fly volume holds the database and the Asset files together, as they stood at one moment, so putting
one back keeps them matched. For v2026.12.19.2, and any release whose backup downloads as `.db.gz`, it is the only way to
get the Asset files back. Fly takes one a day and keeps it 5 days unless set otherwise. Anything written after the
snapshot is lost. Take one of your own before a deploy, and before you put an older one back.

```powershell
fly volumes list                              # the volume's id, vol_..., its region and its size
fly volumes snapshots create <volume id>      # a snapshot of what is there now
fly volumes snapshots list <volume id>        # its snapshots, vs_..., newest first
```

A snapshot holds data, not the app's version. Note the release you are on before you deploy: `fly releases --image`
lists each one's image. To undo a deploy, go back to the release before it first, then put the snapshot back:

1. Deploy the earlier release, with `fly deploy --ha=false --image <its image>`, or from its tag with
   `fly deploy --ha=false` as in [Deploying](deploying.md), so that there is still one machine. If the deploy upgraded the database, the earlier release finds a newer one and waits
   without changing it, as in [Database versions](database-versions.md). Choose nothing on the page it shows: the
   snapshot replaces that database next.
2. Put the snapshot taken before the deploy back, as below. The copy of the machine keeps the earlier release's image,
   so the database is never started by the newer build, which would upgrade it again and leave it newer than the
   earlier release can read.

To put one back:

1. Make a volume from the snapshot, in the old volume's region and at least its size, as `fly volumes list` shows them:

   ```powershell
   fly volumes create lapillos_data --snapshot-id <snapshot id> --region <region> -s <size in GB>
   ```

2. Stop the machine, since only one machine may use the database. Start a copy of it on the new volume, in the same
   region, then remove the old machine at once, so that nothing starts it again and writes to the old volume:

   ```powershell
   fly machine list
   fly machine stop <machine id>
   fly machine clone <machine id> --region <region> --attach-volume <new volume id>:/data
   fly machine destroy <machine id>
   ```

   The old volume stays, with nothing attached. Take a snapshot of it now (`fly volumes snapshots create <old volume id>`):
   it holds everything up to the moment the machine stopped, and is the way back if the restore isn't right.
3. Check the logs (`fly logs`). The server should start on the database, upgrading it if it came from an older version,
   as in [Database versions](database-versions.md). The database in a snapshot was taken while the server was writing,
   so SQLite finishes or drops the last write as it would after a power cut. If the logs say `Made a new database`, the
   snapshot has no database in it, as when it was taken in the moment an upgrade puts the upgraded database in place:
   the restore has failed. Keep both volumes and try the snapshot before it. Otherwise open a journey with an image or a
   PDF and check that it shows.
4. Once it looks right, remove the old volume with `fly volumes destroy <old volume id>`, which can't be undone. Until
   then two volumes are named `lapillos_data`, and the machine uses the one it was cloned with.

A copy of the database put back alone, over Asset files from another time, keeps the files that are there, and says which
are missing as above. Files with no Asset take room until they are deleted by hand.

At home, stop the container and put the whole data folder back into an empty volume or folder, the database with its
`-wal` and `-shm` files and the `lapillos-assets` folder together. Keep the current one aside rather than copying over
it: a `-wal` file left from it would be read as part of the database put back.

Checked on 2026-12-21 by copying a running server's folder mid-write and starting another server on the copy: the
database was whole and every Asset's file was read. The Fly commands themselves are from Fly's docs and haven't been run
against this app yet.
