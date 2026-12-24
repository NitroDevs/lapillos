#!/usr/bin/env bash
# Puts a backup back, before the server starts, when one is in the database's folder:
#   restore.tar      A backup downloaded from the app: the database and the files of journeys' Assets.
#   restore.db.gz    A copy of the database alone, such as from the bucket. The Asset files stay as they are.
#   restore.db       The same, decompressed.
# What it replaces is kept beside it, as <name>.before-restore, until the next restore. Everything is made ready in
# restore.making first, and checked, so a backup that is damaged or doesn't fit on the disk changes nothing. Only then is it
# named restore.ready and moved into place, a step at a time, each of which is done again safely if the last start was cut off.
# Run by start.sh, as root, while the server is not running.
# Usage: deploy/restore.sh /data/lapillos.db
set -euo pipefail
# Everything here is the server's own user's alone, as the database is.
umask 077

database=$1
folder=$(dirname "$database")
name=$(basename "$database")
# As the server works it out: Assets:Folder, or a folder named for the database beside it.
assets=${Assets__Folder:-$folder/${name%.*}-assets}
assets=${assets%/}
making=$folder/restore.making
ready=$folder/restore.ready

# Swapping the Asset folder would take the database's own folder with it, if one holds the other.
refuse_shared_folder() {
  if [[ "$(realpath "$folder")/" == "$(realpath --canonicalize-missing "$assets")"/* ]]; then
    echo "$assets holds the database's folder, so it can't be swapped for the one in restore.tar." >&2
    exit 1
  fi
}

if [[ ! -d "$ready" ]]; then
  # Left by a start that was cut off.
  rm -rf "$making"
  left=()
  for backup in restore.tar restore.db.gz restore.db; do
    if [[ -f "$folder/$backup" ]]; then left+=("$backup"); fi
  done
  (( ${#left[@]} > 0 )) || exit 0
  # One left behind would be put back at a later start, over everything written since.
  if (( ${#left[@]} > 1 )); then
    echo "There is more than one backup to put back: ${left[*]}. Leave only the one you want." >&2
    exit 1
  fi
  from=${left[0]}

  if [[ "$from" == restore.tar ]]; then
    refuse_shared_folder
    if mountpoint --quiet "$assets"; then
      echo "$assets is a disk of its own, so it can't be swapped for the one in restore.tar." >&2
      exit 1
    fi
  fi
  trap 'rm -rf "$making"' EXIT
  mkdir "$making"
  case $from in
    restore.tar)
      # Only what the server puts in one, each a plain file: this runs as root, so no link or other path is unpacked.
      listed=$(tar --list --verbose --file "$folder/restore.tar")
      if grep --invert-match --quiet --extended-regexp \
        '^-[^ ]+ +[^ ]+ +[0-9]+ [0-9-]+ [0-9:]+ (lapillos\.db\.gz|assets\.sha256|assets/[0-9a-f]{32}/[0-9a-f]{32})$' <<< "$listed"; then
        echo "restore.tar holds something a backup from the app doesn't." >&2
        exit 1
      fi
      tar --extract --no-same-owner --file "$folder/restore.tar" --directory "$making"
      mkdir -p "$making/assets"
      if [[ ! -f "$making/assets.sha256" ]]; then
        echo "restore.tar has no list of its Asset files, so it isn't whole." >&2
        exit 1
      fi
      # A backup with no Asset files has an empty list, which sha256sum would call an error.
      if [[ -s "$making/assets.sha256" ]]; then
        (cd "$making/assets" && sha256sum --check --strict --quiet ../assets.sha256) >&2
      fi
      if ! cmp --silent <(cut --characters 67- "$making/assets.sha256" | sort) <(cd "$making/assets" && find . -type f -printf '%P\n' | sort); then
        echo "restore.tar holds other Asset files than its list says." >&2
        exit 1
      fi
      gzip --decompress "$making/lapillos.db.gz"
      ;;
    restore.db.gz) gzip --decompress --stdout "$folder/restore.db.gz" > "$making/lapillos.db" ;;
    # A second name for the same file, as there may be no room for two.
    restore.db) ln "$folder/restore.db" "$making/lapillos.db" 2>/dev/null || cp "$folder/restore.db" "$making/lapillos.db" ;;
  esac
  if [[ "$(head --bytes 15 "$making/lapillos.db")" != "SQLite format 3" ]]; then
    echo "$from doesn't hold a database." >&2
    exit 1
  fi
  echo "$from" > "$making/from"

  chmod -R u=rwX,go= "$making"
  # On the disk for good before the backup they came from is deleted, below.
  sync

  # What the restore before this one replaced goes now, so that below nothing is ever deleted.
  rm -rf "$database.before-restore" "$database.before-restore-wal" "$database.before-restore-shm"
  if [[ -d "$making/assets" ]]; then rm -rf "$assets.before-restore"; fi
  mv "$making" "$ready"
  trap - EXIT
fi

from=$(< "$ready/from")
rm -f "$folder/$from"

# The new Asset folder is made ready beside the old one first, whole, as Assets:Folder may be on another disk. It is a whole
# one once restore.ready no longer has it, so that a start that was cut off never takes a part of one for all of it.
arriving=$assets.restoring
if [[ -d "$ready/assets" ]]; then
  refuse_shared_folder
  rm -rf "$arriving"
  (umask 022 && mkdir -p "$(dirname "$assets")")
  if [[ "$(stat --format %d "$ready")" == "$(stat --format %d "$(dirname "$assets")")" ]]; then
    mv "$ready/assets" "$arriving"
  else
    cp --archive "$ready/assets" "$arriving"
    sync
    mv "$ready/assets" "$ready/copied"
  fi
fi
if [[ -d "$arriving" ]]; then
  if [[ -d "$assets" ]]; then mv "$assets" "$assets.before-restore"; fi
  mv "$arriving" "$assets"
fi

if [[ -f "$ready/lapillos.db" ]]; then
  # SQLite keeps recent changes beside the database, in -wal and -shm files. They belong to the database being replaced,
  # so they go with it.
  for part in "" -wal -shm; do
    if [[ -f "$database$part" ]]; then mv "$database$part" "$database.before-restore$part"; fi
  done
  mv "$ready/lapillos.db" "$database"
fi
# No longer something to go on with, before any of it is deleted: what is left of restore.making goes at the next start.
mv "$ready" "$making"
rm -rf "$making"

if [[ "$from" == restore.tar ]]; then
  echo "Put back the database and the Asset files from $from. What they replaced is $database.before-restore and $assets.before-restore." >&2
else
  echo "Put back the database from $from, and no Asset files. The database it replaced is $database.before-restore." >&2
fi
