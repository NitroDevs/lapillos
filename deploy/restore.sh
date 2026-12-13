#!/usr/bin/env bash
# Puts a copy of the database back, before the server starts: when restore.db or restore.db.gz is in the database's
# folder, it replaces the database. The database it replaces is kept beside it as <name>.before-restore, until the next
# restore. Run by start.sh, as root, while the server is not running.
# Usage: deploy/restore.sh /data/lapillos.db
set -euo pipefail

database=$1
folder=$(dirname "$database")

if [[ -f "$folder/restore.db.gz" ]]; then
  gzip --decompress --force "$folder/restore.db.gz"
fi
[[ -f "$folder/restore.db" ]] || exit 0

# SQLite keeps recent changes beside the database, in -wal and -shm files. They belong to the database being replaced,
# so they go with it.
for part in "" -wal -shm; do
  rm -f "$database.before-restore$part"
  if [[ -f "$database$part" ]]; then mv "$database$part" "$database.before-restore$part"; fi
done
mv "$folder/restore.db" "$database"
echo "Put back the database from restore.db. The one it replaced is $database.before-restore." >&2
