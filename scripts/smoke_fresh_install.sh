#!/usr/bin/env bash
# Boots a built image the way a new user does, against an empty PostgreSQL database and an
# empty SQLite one, and checks that the install is usable. Usage: smoke_fresh_install.sh IMAGE
set -euo pipefail

image=${1:?usage: smoke_fresh_install.sh IMAGE}
prefix=lingarr-smoke-$$
network=$prefix-net
database=$prefix-postgres
app=$prefix-app
port=${SMOKE_PORT:-19876}
base=http://127.0.0.1:$port

cleanup() {
    docker rm -f -v "$app" "$database" >/dev/null 2>&1 || true
    docker network rm "$network" >/dev/null 2>&1 || true
}
trap cleanup EXIT

fail() {
    echo "FAILED: $*" >&2
    docker logs --tail 60 "$app" >&2 2>&1 || true
    exit 1
}

# wait_for DESCRIPTION COMMAND... retries for up to 90 seconds, giving up if the app exits
wait_for() {
    local description=$1
    shift
    for _ in $(seq 1 90); do
        "$@" >/dev/null 2>&1 && return 0
        [ "$(docker inspect -f '{{.State.Running}}' "$app" 2>/dev/null)" != false ] ||
            fail "the app exited while waiting for $description"
        sleep 1
    done
    fail "timed out waiting for $description"
}

app_answers() {
    curl -fsS "$base/api/version"
}

setting_is() {
    [ "$(curl -fsS "$base/api/setting/$1")" = "$2" ]
}

sync_jobs_enabled() {
    curl -fsS "$base/api/schedule/jobs" | python3 -c '
import json, sys
enabled = {job["id"]: job["isEnabled"] for job in json.load(sys.stdin)}
sys.exit(0 if enabled.get("SyncMovieJob") and enabled.get("SyncShowJob") else 1)'
}

check_install() {
    local label=$1
    shift
    echo "== $label: empty database"
    docker rm -f -v "$app" >/dev/null 2>&1 || true
    docker run -d --name "$app" --network "$network" -p "127.0.0.1:$port:8080" "$@" "$image" >/dev/null

    wait_for "$label startup" app_answers
    sync_jobs_enabled || fail "$label: movie and show sync are not scheduled"

    curl -fsS "$base/api/setting/encrypted" -H 'Content-Type: application/json' -d '{
        "key": "radarr_instances",
        "value": "[{\"id\":\"default\",\"name\":\"Radarr\",\"url\":\"http://radarr.invalid:7878\",\"apiKey\":\"0123456789abcdef0123456789abcdef\"}]"
    }' >/dev/null
    wait_for "$label: the Movies page to unlock after saving Radarr" setting_is radarr_settings_completed true

    echo "ok: $label"
}

docker network create "$network" >/dev/null
docker run -d --name "$database" --network "$network" \
    -e POSTGRES_DB=lingarr -e POSTGRES_USER=lingarr -e POSTGRES_PASSWORD=smoke \
    postgres:16-alpine >/dev/null
wait_for "PostgreSQL" docker exec "$database" pg_isready -h 127.0.0.1 -U lingarr -d lingarr

check_install PostgreSQL \
    -e DB_CONNECTION=postgresql -e DB_HOST="$database" -e DB_PASSWORD=smoke
check_install SQLite \
    -e DB_CONNECTION=sqlite -e SQLITE_DB_PATH=lingarr.db
