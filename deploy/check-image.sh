#!/usr/bin/env bash
# Checks a built Lapillos image without deploying it: the server won't start without Cloudflare Access's settings, and
# with them refuses a request that has no Access token. With no sign-in, it starts as the app user, serves the
# web app and the api inside the container, refuses a host it doesn't know, keeps its database on /data, and puts back
# a backup left there when it starts again: the database alone as restore.db.gz, and with its Asset files as restore.tar.
# Usage: deploy/check-image.sh [image], after: docker build -t lapillos .
set -euo pipefail

image=${1:-lapillos}

# Access is on in the image, so without its settings the server refuses to start, and says why.
if refusal=$(docker run --rm --env LanguageModel=Scripted --tmpfs /data "$image" 2>&1); then
  echo "The server started without Access's settings" >&2; exit 1
fi
grep -q 'Access:TeamDomain is not set' <<< "$refusal" && grep -q 'SignIn:PublicUrl is not set' <<< "$refusal" || { echo "$refusal" >&2; echo "No clear refusal without Access's settings" >&2; exit 1; }
echo "Without Access's settings: refused to start"

name=lapillos-check-$$
# A volume rather than memory, so that the database is still there when the container starts again.
docker volume create "$name" > /dev/null
# It won't start with a time zone it can't find, so this also checks that the image has time zones.
docker run --detach --name "$name" --env LanguageModel=Scripted --env SignIn__Mode=None \
  --env WritingLimit__TimeZone=America/New_York --volume "$name:/data" "$image" > /dev/null
finish() {
  local status=$?
  (( status == 0 )) || docker logs "$name" 2>&1 | tail -40
  docker rm --force "$name" > /dev/null
  docker volume rm "$name" > /dev/null
}
trap finish EXIT

# Asks the server from inside the container, since nothing outside it can reach the server.
status_of() {
  docker exec "$name" bash -c \
    'exec 3<>/dev/tcp/localhost/8080 && printf "GET %s HTTP/1.0\r\nHost: %s\r\n\r\n" "$1" "$2" >&3 && head -1 <&3' \
    _ "$1" "${2:-localhost}" | cut -d' ' -f2
}

for _ in $(seq 30); do
  [[ "$(status_of /api/journeys 2>/dev/null)" == 200 ]] && break
  sleep 1
done

expect() {
  local got
  got=$(status_of "$2" "${3:-localhost}")
  if [[ "$got" != "$1" ]]; then echo "GET $2 (Host: ${3:-localhost}) answered ${got:-nothing}, expected $1" >&2; exit 1; fi
  echo "GET $2 (Host: ${3:-localhost}): $got"
}

expect 200 /api/journeys
expect 200 /
expect 200 /journeys
expect 404 /api/nothing
expect 400 /api/journeys lapillos.example

[[ "$(docker exec "$name" ps -o user= -C dotnet)" == app ]] || { echo "The server is not running as app" >&2; exit 1; }
docker exec "$name" test -f /data/lapillos.db || { echo "No database in /data" >&2; exit 1; }

# A copy left as restore.db.gz is put back when the container starts again, keeping the database it replaces.
docker exec "$name" bash -c 'gzip --stdout /data/lapillos.db > /data/restore.db.gz'
docker restart "$name" > /dev/null
for _ in $(seq 30); do
  [[ "$(status_of /api/journeys 2>/dev/null)" == 200 ]] && break
  sleep 1
done
expect 200 /api/journeys
docker exec "$name" test -f /data/lapillos.db.before-restore || { echo "The replaced database wasn't kept" >&2; exit 1; }
if docker exec "$name" test -e /data/restore.db.gz -o -e /data/restore.db; then echo "The copy was left in /data" >&2; exit 1; fi
[[ "$(docker exec "$name" stat -c %U /data/lapillos.db)" == app ]] || { echo "The restored database isn't the app's" >&2; exit 1; }
# Read whole first: grep -q stops reading early, which pipefail would count as docker logs failing.
logs=$(docker logs "$name" 2>&1)
grep -q 'Put back the database from restore.db' <<< "$logs" || { echo "Nothing says the copy was put back" >&2; exit 1; }
echo "A copy left as restore.db.gz: put back"

# A backup with its Asset files, as the app makes it, left as restore.tar: the folder of files is swapped with the database,
# and a backup whose file isn't what its list says changes nothing.
docker exec "$name" bash -c '
  set -euo pipefail
  mkdir -p /tmp/backup/assets/0190a000000070008000000000000001 /data/lapillos-assets/before && cd /tmp/backup
  echo old > /data/lapillos-assets/before/file
  echo new > assets/0190a000000070008000000000000001/0190a000000070008000000000000002
  gzip --stdout /data/lapillos.db > lapillos.db.gz
  (cd assets && sha256sum 0190a000000070008000000000000001/0190a000000070008000000000000002) > assets.sha256
  tar --create --file /data/restore.tar lapillos.db.gz assets.sha256 assets/0190a000000070008000000000000001/0190a000000070008000000000000002'
docker restart "$name" > /dev/null
for _ in $(seq 30); do
  [[ "$(status_of /api/journeys 2>/dev/null)" == 200 ]] && break
  sleep 1
done
expect 200 /api/journeys
[[ "$(docker exec "$name" cat /data/lapillos-assets/0190a000000070008000000000000001/0190a000000070008000000000000002)" == new && "$(docker exec "$name" cat /data/lapillos-assets.before-restore/before/file)" == old ]] \
  || { echo "The Asset files weren't swapped for the backup's" >&2; exit 1; }
[[ "$(docker exec "$name" stat -c %U:%a /data/lapillos-assets/0190a000000070008000000000000001/0190a000000070008000000000000002)" == app:600 ]] || { echo "The restored Asset files aren't the app's alone" >&2; exit 1; }
if docker exec "$name" bash -c 'ls /data/restore.* 2>/dev/null'; then echo "The backup was left in /data" >&2; exit 1; fi
docker exec "$name" bash -c 'cd /tmp/backup && echo other > assets/0190a000000070008000000000000001/0190a000000070008000000000000002 && tar --create --file /data/restore.tar lapillos.db.gz assets.sha256 assets/0190a000000070008000000000000001/0190a000000070008000000000000002'
docker restart "$name" > /dev/null
for _ in $(seq 30); do
  [[ "$(status_of /api/journeys 2>/dev/null)" == 200 ]] && break
  sleep 1
done
expect 200 /api/journeys
[[ "$(docker exec "$name" cat /data/lapillos-assets/0190a000000070008000000000000001/0190a000000070008000000000000002)" == new ]] || { echo "A damaged backup was put back" >&2; exit 1; }
logs=$(docker logs "$name" 2>&1)
grep -q "couldn't be put back" <<< "$logs" || { echo "Nothing says the damaged backup wasn't put back" >&2; exit 1; }
echo "A backup left as restore.tar: put back, and refused when damaged"

# With Access's settings, a request without a token is refused, before Cloudflare's keys are even needed.
docker rm --force "$name" > /dev/null
docker run --detach --name "$name" --env LanguageModel=Scripted --env Access__TeamDomain=lapillos.cloudflareaccess.com \
  --env Access__Audience=check-image --env SignIn__PublicUrl=https://lapillos.example.com --tmpfs /data "$image" > /dev/null
for _ in $(seq 30); do
  [[ "$(status_of /api/journeys 2>/dev/null)" == 401 ]] && break
  sleep 1
done
# The api says to sign in again. A page is refused as before.
expect 401 /api/journeys
expect 403 /

echo "The image works."
