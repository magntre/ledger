set -eu

cd "$(dirname "$0")/.."

sdk=$(sed -n 's/^FROM \([^ ]*\) AS build$/\1/p' Dockerfile)
postgres=$(sed -n 's/^ *image: \(postgres:[^ ]*\)$/\1/p' compose.yaml)
image=magntre-ledger:image-test
run=magntre-ledger-image-$$
network=$run
volume=$run
database=$run-database
server=$run-server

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
  docker volume rm --force "$volume" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
}
trap cleanup EXIT
docker network create --internal "$network" >/dev/null

docker run --rm --interactive --volume "$volume:/pki" --entrypoint sh "$sdk" -s <<'PKI'
set -eu
mkdir /pki/database /pki/ledger /tmp/ca
cd /tmp/ca

authority() {
  openssl genpkey -quiet -algorithm ML-DSA-87 -out "$1.key"
  openssl req -x509 -key "$1.key" -days 1 -subj "/CN=$1" \
    -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign -out "$1.pem"
}

server() {
  openssl genpkey -quiet -algorithm ML-DSA-87 -out "$3/server.key"
  printf 'keyUsage=digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:%s\n' "$2" > server.ext
  openssl req -new -key "$3/server.key" -subj "/CN=$2" -out server.csr
  openssl x509 -req -in server.csr -CA "$1.pem" -CAkey "$1.key" -CAcreateserial -days 1 \
    -extfile server.ext -out "$3/server.pem"
}

for name in database-ca server-ca caller-ca core-ca; do
  authority "$name"
done
server database-ca database /pki/database
server server-ca ledger /pki/ledger
cp server-ca.pem caller-ca.pem core-ca.pem database-ca.pem /pki/ledger/
openssl rand -base64 32 | tr '+/' '-_' | tr -d '=\n' > /pki/ledger/core.secret

chmod 755 /pki/database /pki/ledger
chmod 644 /pki/database/*.pem /pki/ledger/*.pem
chmod 600 /pki/database/server.key /pki/ledger/server.key
chmod 400 /pki/ledger/core.secret
chown -R 999:999 /pki/database
chown -R 1654:1654 /pki/ledger
PKI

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
  --volume "$volume:/pki:ro" --tmpfs /var/lib/postgresql --env POSTGRES_HOST_AUTH_METHOD=trust \
  "$postgres" postgres -c ssl=on -c ssl_cert_file=/pki/database/server.pem \
  -c ssl_key_file=/pki/database/server.key -c ssl_groups=MLKEM1024 >/dev/null
await docker exec "$database" pg_isready -h 127.0.0.1 -U postgres

docker run --rm "$image" migrate --help |
  sed -n 's/^ *\(CREATE .*;\)$/\1/p' |
  sed 's/<database>/ledger/' |
  docker exec --interactive "$database" psql --quiet -v ON_ERROR_STOP=1 -U postgres

ledger() {
  docker run --read-only --network "$network" --volume "$volume:/pki:ro" "$@"
}
connection='Host=database;Database=ledger;Root Certificate=/pki/ledger/database-ca.pem'

ledger --rm --env "MAGNTRE_MIGRATOR_CONNECTION=$connection;Username=magntre_migrator" "$image" migrate
ledger --rm --env "MAGNTRE_SERVER_CONNECTION=$connection;Username=magntre_server" "$image" check
ledger --detach --name "$server" --network-alias ledger \
  --env "MAGNTRE_SERVER_CONNECTION=$connection;Username=magntre_server" \
  --env MAGNTRE_LISTEN=0.0.0.0:8443 \
  --env MAGNTRE_TLS_CERTIFICATE=/pki/ledger/server.pem \
  --env MAGNTRE_TLS_KEY=/pki/ledger/server.key \
  --env MAGNTRE_TLS_SERVER_CA=/pki/ledger/server-ca.pem \
  --env MAGNTRE_TLS_CALLER_CA=/pki/ledger/caller-ca.pem \
  --env MAGNTRE_CORE_ADDRESS=core.invalid:8443 \
  --env MAGNTRE_CORE_CA=/pki/ledger/core-ca.pem \
  --env MAGNTRE_CORE_SECRET_FILE=/pki/ledger/core.secret \
  --env MAGNTRE_CORE_ISSUER=core.example \
  --env MAGNTRE_TARGET_NAME=ledger \
  "$image" >/dev/null

handshake() {
  echo | docker run --rm --interactive --network "$network" --volume "$volume:/pki:ro" --entrypoint timeout "$sdk" \
    5 openssl s_client -connect ledger:8443 -tls1_3 -groups "$1" -alpn h2 \
    -CAfile /pki/ledger/server-ca.pem -verify_return_error -verify_hostname ledger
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
