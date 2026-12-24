#!/usr/bin/env bash
# Starts Lapillos, and cloudflared beside it when TUNNEL_TOKEN is set. When either stops, the other is stopped and the
# container ends, so that the host restarts both together.
set -uo pipefail

# A newly mounted disk belongs to root. Hand the database's folder to the user the app runs as.
data=$(dirname "${Database__Path:-/data/lapillos.db}")
mkdir -p "$data"
# A backup left in the folder as restore.tar, or a copy of the database as restore.db.gz or restore.db, is put back first.
lapillos-restore "${Database__Path:-/data/lapillos.db}" || echo "The backup left in $data couldn't be put back, so the database is as it was. Delete restore.tar, restore.db.gz or restore.db from $data, or replace it." >&2
chown -R app:app "$data"

# Both programs run as the image's unprivileged user, each started directly so that a signal reaches it.
as_app=(setpriv --reuid=app --regid=app --init-groups --inh-caps=-all)

# Neither is given the other's secret.
"${as_app[@]}" env -u TUNNEL_TOKEN dotnet /app/Lapillos.dll &

if [[ -n "${TUNNEL_TOKEN:-}" ]]; then
  # cloudflared reads the token from TUNNEL_TOKEN, so it never appears in the list of running processes.
  "${as_app[@]}" env -u OpenAI__ApiKey -u Anthropic__ApiKey -u Gemini__ApiKey -u Zotero__ApiKey -u Sources__Plex__Token \
    -u Backup__AccessKeyId -u Backup__SecretAccessKey cloudflared tunnel --no-autoupdate run &
else
  echo "TUNNEL_TOKEN is not set, so cloudflared is not started." >&2
fi

stop() { kill -TERM $(jobs -p) 2>/dev/null; }
trap stop TERM INT

wait -n
status=$?
stop
wait
exit "$status"
