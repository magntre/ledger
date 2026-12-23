set -eu

cd "$(dirname "$0")/.."

sdk=$(sed -n 's/^FROM \([^ ]*\) AS build$/\1/p' Dockerfile)
postgres=$(sed -n 's/^ *image: \(postgres:[^ ]*\)$/\1/p' compose.yaml)
guide=docs/operations/serve-setup.md
image=magntre-ledger:image-test
run=magntre-ledger-image-$$
network=$run
volume=$run
database_volume=$run-database-files
database=$run-database
server=$run-server

block() {
  awk -v heading="$1" -v fence="\`\`\`$2" '
    /^## / { inside = index($0, heading) > 0 }
    copy && $0 == "```" { exit }
    copy { print }
    inside && $0 == fence { copy = 1 }
  ' "$guide"
}

certificates=$(block Certificates sh)
ownership=$(for step in 'Migrate the database' 'Run serve'; do
  block "$step" sh | sed -n '/^chmod /p; s/^sudo //p'
done)
settings=$(block 'Run serve' ini)
migration=$(block 'Migrate the database' ini)
if [ -z "$certificates" ] || [ -z "$ownership" ] || [ -z "$settings" ] || [ -z "$migration" ]; then
  echo "$guide lacks the commands or the variables that this check takes from it" >&2
  exit 1
fi

docker build --quiet --tag "$image" .

user=$(docker image inspect --format '{{.Config.User}}' "$image")
if [ "$user" != 1654 ]; then
  echo "the image runs as '$user', not as 1654" >&2
  exit 1
fi

cleanup() {
  status=$?
  if [ "$status" -ne 0 ]; then
    docker logs --tail 40 "$database" >&2 || true
    docker logs --tail 40 "$server" >&2 || true
  fi
  docker rm --force --volumes "$server" "$database" >/dev/null 2>&1 || true
  docker volume rm --force "$volume" "$database_volume" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
  rm -f "$environment"
}
environment=$(mktemp)
trap cleanup EXIT
docker network create --internal "$network" >/dev/null

{
  printf 'set -eu\nmkdir /tmp/work\ncd /tmp/work\n'
  printf '%s\n' "$certificates" | sed 's/^host=.*/host=ledger/'
  cat <<'DATABASE'
authority database-ca
openssl genpkey -algorithm ML-DSA-87 -out /database/server.key
openssl req -new -key /database/server.key -subj /CN=database -out ca/database.csr
printf 'keyUsage=digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:database\n' > ca/database.ext
openssl x509 -req -in ca/database.csr -CA pki/database-ca.pem -CAkey ca/database-ca.key -CAcreateserial \
  -CAserial ca/database-ca.srl -days 1 -extfile ca/database.ext -out /database/server.pem
chmod 644 /database/server.pem
chown -R 999:999 /database
openssl rand -base64 32 | tr '+/' '-_' | tr -d '=\n' > pki/core.secret
mkdir migrator
cp pki/database-ca.pem migrator/
echo 'database:5432:ledger:magntre_migrator:throwaway' > migrator/migrator.pgpass
echo 'database:5432:ledger:magntre_server:throwaway' > pki/server.pgpass
DATABASE
  printf '%s\n' "$ownership"
  echo 'cp -p migrator/migrator.pgpass pki/* /pki/'
} | docker run --rm --interactive --volume "$volume:/pki" --volume "$database_volume:/database" \
  --entrypoint sh "$sdk" -s

await() {
  attempts=0
  until answer=$("$@" 2>&1); do
    attempts=$((attempts + 1))
    if [ "$attempts" -eq 30 ]; then
      printf 'gave up waiting for %s:\n%s\n' "$*" "$answer" >&2
      exit 1
    fi
    sleep 1
  done
}

docker run --detach --name "$database" --network "$network" --network-alias database \
  --volume "$database_volume:/database:ro" --tmpfs /var/lib/postgresql --env POSTGRES_PASSWORD=throwaway \
  "$postgres" postgres -c ssl=on -c ssl_cert_file=/database/server.pem \
  -c ssl_key_file=/database/server.key -c ssl_groups=MLKEM1024 >/dev/null
await docker exec "$database" pg_isready -h 127.0.0.1 -U postgres

docker run --rm "$image" migrate --help |
  sed -n 's/^ *\(CREATE .*;\)$/\1/p' |
  sed 's/<database>/ledger/; s/LOGIN;$/LOGIN PASSWORD '\''throwaway'\'';/' |
  docker exec --interactive "$database" psql --quiet -v ON_ERROR_STOP=1 -U postgres

ledger() {
  docker run --read-only --network "$network" --volume "$volume:/pki:ro" "$@"
}
hosts='s/Host=db\.example\.org;/Host=database;/; s/core\.example\.org:/core.invalid:/'

printf '%s\n' "$migration" | sed "$hosts" > "$environment"
ledger --rm --env-file "$environment" "$image" migrate
printf '%s\n' "$settings" | sed "$hosts" > "$environment"
ledger --rm --env-file "$environment" "$image" check
ledger --detach --name "$server" --network-alias ledger --env-file "$environment" "$image" >/dev/null

handshake() {
  echo | docker run --rm --interactive --network "$network" --volume "$volume:/pki:ro" --entrypoint timeout "$sdk" \
    5 openssl s_client -connect ledger:8443 -tls1_3 -groups "$1" -alpn h2 \
    -CAfile /pki/server-ca.pem -verify_return_error -verify_hostname ledger
}

await handshake MLKEM1024
if answer=$(handshake X25519 2>&1) || ! printf '%s\n' "$answer" | grep -qF 'alert handshake failure'; then
  printf 'the image did not refuse X25519 as expected:\n%s\n' "$answer" >&2
  exit 1
fi

docker stop "$server" >/dev/null
code=$(docker inspect --format '{{.State.ExitCode}}' "$server")
if [ "$code" != 0 ]; then
  echo "serve in the image exited with $code when stopped" >&2
  exit 1
fi
echo "the image migrates, checks, serves and stops cleanly"
