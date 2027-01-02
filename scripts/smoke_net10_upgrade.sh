#!/usr/bin/env bash
# Synthetic settings, encrypted settings, uploaded file preservation and image/database rollback smoke.
# This is not a representative translation-job or OCR acceptance test.
set -euo pipefail
old=${1:?usage: smoke_net10_upgrade.sh OLD_IMAGE NEW_IMAGE}
new=${2:?usage: smoke_net10_upgrade.sh OLD_IMAGE NEW_IMAGE}
prefix=lingarr-upgrade-$$
network=$prefix-net
app=$prefix-app
port=19877
base=http://127.0.0.1:$port
tmp=$(mktemp -d)
volumes=()
databases=()
cleanup() {
  docker rm -f -v "$app" "${databases[@]}" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
  if (("${#volumes[@]}")); then
    docker volume rm "${volumes[@]}" >/dev/null 2>&1 || true
  fi
  rm -rf "$tmp"
}
trap cleanup EXIT
fail() {
  echo "FAILED: $*" >&2
  docker logs --tail 60 "$app" >&2 2>&1 || true
  exit 1
}
wait_for() {
  local desc=$1
  shift
  for _ in $(seq 1 90); do
    "$@" >/dev/null 2>&1 && return 0
    sleep 1
  done
  fail "timed out waiting for $desc"
}
stop_app() {
  docker stop "$app" >/dev/null
  docker rm -v "$app" >/dev/null
}
new_volume() {
  volumes+=("$1")
  docker volume create "$1" >/dev/null
}
copy_volume() {
  # Source app is stopped; SQLite WAL and all config files stay together.
  docker run --rm --user 0:0 --entrypoint sh \
    -v "$1:/source:ro" -v "$2:/dest" "$old" \
    -ec 'cp -a /source/. /dest/'
}
sqlite_history() {
  local volume=$1 label=$2
  local path="$tmp/$label"
  mkdir -p "$path"
  docker run --rm --user 0:0 --entrypoint sh -v "$volume:/source:ro" "$old" \
    -ec 'test -s /source/lingarr.db; test -s /source/Hangfire.db; tar -C /source -cf - lingarr.db Hangfire.db $(for f in lingarr.db-wal lingarr.db-shm Hangfire.db-wal Hangfire.db-shm; do [ ! -f "/source/$f" ] || printf "%s " "$f"; done)' | tar -xf - -C "$path"
  python3 - "$path/lingarr.db" > "$tmp/$label.migrations" <<'PY'
import sqlite3, sys
with sqlite3.connect(sys.argv[1]) as db:
    assert db.execute("PRAGMA integrity_check").fetchall() == [("ok",)]
    rows = db.execute('SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId"').fetchall()
    assert rows, "migration history empty"
    print(*(row[0] for row in rows), sep="\n")
from pathlib import Path
with sqlite3.connect(Path(sys.argv[1]).with_name("Hangfire.db")) as db:
    assert db.execute("PRAGMA integrity_check").fetchall() == [("ok",)]
    assert db.execute("SELECT COUNT(*) FROM sqlite_master WHERE type='table'").fetchone()[0] > 0
PY
}
pg_history() {
  docker exec "$1" psql -U lingarr -d lingarr -XAt -v ON_ERROR_STOP=1 \
    -c 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId"' > "$tmp/$2.migrations"
  test -s "$tmp/$2.migrations"
}
new_db() {
  local db=$1
  databases+=("$db")
  docker run -d --name "$db" --network "$network" \
    -e POSTGRES_DB=lingarr -e POSTGRES_USER=lingarr -e POSTGRES_PASSWORD=smoke \
    postgres:16-alpine >/dev/null
  wait_for "$db" docker exec "$db" pg_isready -h 127.0.0.1 -U lingarr -d lingarr
}
start_app() {
  local image=$1 volume=$2
  shift 2
  docker run -d --name "$app" --network "$network" -p "127.0.0.1:$port:8080" \
    -v "$volume:/app/config" "$@" "$image" >/dev/null
  wait_for "application startup" curl -fsS "$base/api/version"
}
verify_setting() {
  local expected=$1
  [ "$(curl -fsS "$base/api/setting/theme")" = "$expected" ] || fail "theme setting mismatch"
  curl -fsS "$base/api/schedule/jobs" | python3 -c '
import json, sys
enabled = {j["id"]: j["isEnabled"] for j in json.load(sys.stdin)}
assert enabled.get("SyncMovieJob") and enabled.get("SyncShowJob")
'
}
set_theme() {
  local value=$1
  curl -fsS "$base/api/setting" -H 'Content-Type: application/json' \
    -d "{\"key\":\"theme\",\"value\":\"$value\"}" >/dev/null
}
seed_workspace() {
  curl -fsS "$base/api/setting/encrypted" -H 'Content-Type: application/json' \
    -d '{"key":"net10_acceptance_encrypted_marker","value":"synthetic-not-a-secret"}' >/dev/null
  curl -fsS "$base/api/setting" -H 'Content-Type: application/json' \
    -d '{"key":"upload_workspace_storage_root","value":"/app/config/net10-acceptance-uploads"}' >/dev/null
  cat > "$tmp/smoke.en.srt" <<'SRT'
1
00:00:01,000 --> 00:00:03,000
Synthetic subtitle test.

2
00:00:05,125 --> 00:00:06,750
Second cue.
SRT
  batch=$(curl -fsS "$base/api/uploadworkspace/batches" -H 'Content-Type: application/json' \
    -d '{"name":"net10-acceptance","targetLanguage":"pl","defaultRemuxEnabled":false}' |
    python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  curl -fsS "$base/api/uploadworkspace/batches/$batch/files" \
    -F "files=@$tmp/smoke.en.srt;type=application/x-subrip" > "$tmp/upload.json"
  artifact=$(python3 - "$tmp/upload.json" <<'PY'
import json, sys
d=json.load(open(sys.argv[1]))
assert len(d["files"]) == 1
assert d["files"][0]["originalFileName"] == "smoke.en.srt"
print(next(x["id"] for x in d["files"][0]["artifacts"] if x["kind"] == "OriginalUpload" and x["isDownloadable"]))
PY
)
  verify_workspace
}
verify_workspace() {
  curl -fsS "$base/api/setting/multiple/encrypted/get" -H 'Content-Type: application/json' \
    -d '["net10_acceptance_encrypted_marker"]' | python3 -c \
    'import json,sys; assert json.load(sys.stdin)["net10_acceptance_encrypted_marker"] == "synthetic-not-a-secret"'
  curl -fsS "$base/api/uploadworkspace/batches/$batch" | python3 -c \
    'import json,sys; d=json.load(sys.stdin); assert d["name"]=="net10-acceptance"; assert d["targetLanguage"]=="pl"; assert len(d["files"])==1; assert d["files"][0]["originalFileName"]=="smoke.en.srt"'
  curl -fsS "$base/api/uploadworkspace/artifacts/$artifact/download" > "$tmp/download.srt"
  cmp "$tmp/smoke.en.srt" "$tmp/download.srt"
}
docker network create "$network" >/dev/null
for provider in sqlite postgresql; do
  source=$prefix-$provider-source
  upgraded=$prefix-$provider-upgraded
  rollback=$prefix-$provider-rollback
  for volume in "$source" "$upgraded" "$rollback"; do new_volume "$volume"; done
  if [ "$provider" = sqlite ]; then
    args=(-e DB_CONNECTION=sqlite -e SQLITE_DB_PATH=lingarr.db)
    start_app "$old" "$source" "${args[@]}"
  else
    db_source=$prefix-db-source
    db_upgrade=$prefix-db-upgrade
    db_rollback=$prefix-db-rollback
    new_db "$db_source"
    start_app "$old" "$source" -e DB_CONNECTION=postgresql -e DB_HOST="$db_source" -e DB_PASSWORD=smoke
  fi
  set_theme dark
  verify_setting dark
  seed_workspace
  stop_app
  if [ "$provider" = sqlite ]; then sqlite_history "$source" sqlite-old; else pg_history "$db_source" pg-old; fi
  copy_volume "$source" "$upgraded"
  copy_volume "$source" "$rollback"
  if [ "$provider" = sqlite ]; then
    start_app "$new" "$upgraded" "${args[@]}"
  else
    docker exec "$db_source" pg_dump -U lingarr -d lingarr -Fc > "$tmp/postgres.dump"
    for db in "$db_upgrade" "$db_rollback"; do
      new_db "$db"
      docker exec -i "$db" pg_restore -U lingarr -d lingarr --exit-on-error < "$tmp/postgres.dump"
    done
    start_app "$new" "$upgraded" -e DB_CONNECTION=postgresql -e DB_HOST="$db_upgrade" -e DB_PASSWORD=smoke
  fi
  verify_setting dark
  verify_workspace
  set_theme light
  verify_setting light
  stop_app
  if [ "$provider" = sqlite ]; then
    sqlite_history "$upgraded" sqlite-new
    cmp "$tmp/sqlite-old.migrations" "$tmp/sqlite-new.migrations"
    start_app "$old" "$rollback" "${args[@]}"
  else
    pg_history "$db_upgrade" pg-new
    cmp "$tmp/pg-old.migrations" "$tmp/pg-new.migrations"
    start_app "$old" "$rollback" -e DB_CONNECTION=postgresql -e DB_HOST="$db_rollback" -e DB_PASSWORD=smoke
  fi
  verify_setting dark
  verify_workspace
  stop_app
  if [ "$provider" = sqlite ]; then
    sqlite_history "$rollback" sqlite-rollback
    cmp "$tmp/sqlite-old.migrations" "$tmp/sqlite-rollback.migrations"
  else
    pg_history "$db_rollback" pg-rollback
    cmp "$tmp/pg-old.migrations" "$tmp/pg-rollback.migrations"
  fi
  echo "ok: $provider copied database and rollback retain settings and exact uploaded SRT bytes"
done
