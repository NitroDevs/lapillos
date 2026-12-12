#!/usr/bin/env bash
# Checks a built Lapillos image without deploying it: the server starts as the app user, serves the web app and the
# api inside the container, refuses a host it doesn't know, and keeps its database on /data.
# Usage: deploy/check-image.sh [image], after: docker build -t lapillos .
set -euo pipefail

image=${1:-lapillos}
name=lapillos-check-$$
docker run --detach --name "$name" --env LanguageModel=Scripted --tmpfs /data "$image" > /dev/null
finish() {
  local status=$?
  (( status == 0 )) || docker logs "$name" 2>&1 | tail -40
  docker rm --force "$name" > /dev/null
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
echo "The image works."
