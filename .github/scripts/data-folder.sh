#!/usr/bin/env bash
# Starts a built Shelf image with /data given in each way the install guide describes, and checks that it runs as the
# user asked for and can write there, or stops and says why. Usage: data-folder.sh <image>
# Everything is looked at from inside containers, so the script needs neither root nor sudo.
set -euo pipefail
image="$1"
run="shelf-data-$$"
folder="$(mktemp -d)"
failed=0
trap 'docker rm -f "$run" > /dev/null 2>&1 || true; docker volume rm "$run" > /dev/null 2>&1 || true
  docker run --rm -v "$folder:/mounted" --entrypoint sh "$image" -c "rm -rf /mounted/*" > /dev/null 2>&1 || true; rm -rf "$folder"' EXIT

# starts <what> <uid:gid it should run as> <docker options...>
starts() {
  local what="$1" wanted="$2" answered=no user owner
  shift 2
  docker run -d --name "$run" -p 127.0.0.1::8080 "$@" "$image" > /dev/null
  local address
  address="$(docker port "$run" 8080 | head -n 1)"
  for _ in $(seq 1 60); do
    if curl -fsS "http://$address/health" > /dev/null 2>&1; then answered=yes; break; fi
    sleep 1
  done
  user="$(docker exec "$run" sh -c 'awk "/^Uid|^Gid/ { print \$2 }" /proc/1/status | paste -sd:' 2> /dev/null || echo none)"
  owner="$(docker exec "$run" stat -c '%u:%g' /data/shelf.db 2> /dev/null || echo none)"
  if [ "$answered" = yes ] && [ "$user" = "$wanted" ] && [ "$owner" = "$wanted" ]; then
    echo "ok    $what: runs as $user, and the database is $owner's"
  else
    echo "FAIL  $what: answered $answered, runs as $user, database $owner's, where $wanted was wanted" >&2
    docker logs "$run" 2>&1 | tail -n 15 >&2
    failed=1
  fi
  docker rm -f "$run" > /dev/null
}

# stops <what> <words it should say> <docker options...>
stops() {
  local what="$1" words="$2" said status=0
  shift 2
  said="$(timeout 60 docker run --name "$run" "$@" "$image" 2>&1)" || status=$?
  if [ "$status" != 0 ] && [ "$status" != 124 ] && grep -q "$words" <<< "$said"; then
    echo "ok    $what: stops, and says why"
  else
    echo "FAIL  $what: exit $status, and it said:" >&2
    tail -n 15 <<< "$said" >&2
    failed=1
  fi
  docker rm -f "$run" > /dev/null
}

# A new folder from the host, owned by the given user.
fresh() {
  docker run --rm -v "$folder:/mounted" --entrypoint sh "$image" -c "rm -rf /mounted/data && mkdir /mounted/data && chown $1 /mounted/data"
}

starts "a named volume" 1654:1654 -v "$run:/data"
starts "the same volume with PUID and PGID changed" 99:100 -v "$run:/data" -e PUID=99 -e PGID=100
fresh 0:0
starts "a folder of root's, with PUID and PGID" 568:568 -v "$folder/data:/data" -e PUID=568 -e PGID=568
fresh 1000:1000
starts "a folder of the user's own, with --user" 1000:1000 -v "$folder/data:/data" --user 1000:1000
stops "a folder mounted read-only" "cannot write to /data" -v "$folder/data:/data:ro"
fresh 0:0
stops "a folder of root's, with --user" "/data" -v "$folder/data:/data" --user 1000:1000
exit "$failed"
