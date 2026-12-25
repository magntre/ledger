# Running PostgreSQL in a container

This page makes a certificate authority for the database, gives PostgreSQL a server certificate and runs it
in a container that accepts the ledger over TLS only. It is one way to meet what
[PostgreSQL authentication](postgres-setup.md) asks for, on one machine with Docker. A PostgreSQL that
already runs needs only that page.

Checked by hand with the `postgres:19.0` image, Docker and Npgsql 11.0.0.

## 1. Certificates

On a machine of your own with OpenSSL 3.5 or later, in a folder outside any repository:

```sh
umask 077
mkdir dbca db

openssl genpkey -algorithm ML-DSA-87 -out dbca/ca.key
openssl req -x509 -key dbca/ca.key -days 1095 -subj "/CN=database-ca" \
  -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign -out db/ca.pem

openssl genpkey -algorithm ML-DSA-87 -out db/server.key
openssl req -new -key db/server.key -subj "/CN=db" -out dbca/server.csr
printf 'keyUsage=digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:db\n' > dbca/server.ext
openssl x509 -req -in dbca/server.csr -CA db/ca.pem -CAkey dbca/ca.key -CAcreateserial \
  -CAserial dbca/ca.srl -days 397 -extfile dbca/server.ext -out db/server.pem
```

`db` is the name the ledger reaches the database by. The authority lasts three years and the server
certificate 397 days. `dbca/` holds the authority's key: keep a copy somewhere safe, and never put it on
the machine that runs the database.

## 2. The superuser's password and pg_hba.conf

```sh
openssl rand -hex 24 > db/superuser.password

cat > db/pg_hba.conf <<'END'
local      all          postgres               trust
local      replication  postgres               trust
hostnossl  all          all               all  reject
hostssl    ledger       magntre_migrator  all  scram-sha-256
hostssl    ledger       magntre_server    all  scram-sha-256
END
```

Copy the `db/` folder, and only that one, to the machine that runs the database. There, in the folder that
holds it:

```sh
chmod 755 db
chmod 644 db/ca.pem db/server.pem db/pg_hba.conf
sudo chown 999:999 db/server.key db/superuser.password
sudo chmod 400 db/server.key db/superuser.password
```

User 999 is the image's `postgres`, which has to own the key. The two `local` lines let the superuser in over
the socket inside the container without a password, so whoever can run `docker exec` on it is a superuser of
the database. The superuser cannot
log in over the network.

## 3. Run PostgreSQL

```sh
docker network create ledger-db
docker run --detach --name db --network ledger-db --restart unless-stopped \
  -v ledger-db:/var/lib/postgresql -v "$PWD/db:/etc/ledger-db:ro" \
  -e POSTGRES_PASSWORD_FILE=/etc/ledger-db/superuser.password \
  postgres:19.0 \
  -c ssl=on -c ssl_cert_file=/etc/ledger-db/server.pem -c ssl_key_file=/etc/ledger-db/server.key \
  -c hba_file=/etc/ledger-db/pg_hba.conf -c ssl_groups=MLKEM1024 -c password_encryption=scram-sha-256
```

No port is published, so only containers on the network `ledger-db` can reach the database: put nothing
else on it. The records are in the volume `ledger-db`. A later `19.x` image runs on the same volume: stop
`serve`, take a [backup](backup-restore.md), remove the container, run the command again with the new tag and
start `serve`.

The image allows 100 connections. Before you run several ledger servers, read what `serve --help` says about
database connections and raise `max_connections` with another `-c`.

## 4. Roles and database

`migrate --help` of the ledger's image prints the statements that create the two roles and the database. Run
them with the database name `ledger`, which `pg_hba.conf` names, and give each role a password of its own, in:

```sh
docker exec -it db psql -U postgres
```

```
\password magntre_migrator
\password magntre_server
```

## 5. Connect the ledger

In [Running serve with the platform core](serve-setup.md):

- add `--network ledger-db` to the `docker run` of `migrate`, of `serve` and of `check`;
- use `Host=db` in both connection strings, and start each password file line with `db:5432:ledger:`;
- copy `db/ca.pem` to `migrator/database-ca.pem` and `pki/database-ca.pem`.

## Renew the server certificate

`openssl x509 -noout -enddate -in db/server.pem` says when the certificate ends. Before then, run the `openssl req`, `printf` and `openssl x509` lines of step 1 where `dbca/`
is, with the `db/server.key` that stayed there. Copy the new `db/server.pem` over the one on the database
machine and reload:

```sh
docker exec db psql -U postgres -c 'SELECT pg_reload_conf()'
docker logs --since 1m db
```

If the log shows that the file did not load, the old certificate is still in use.

## Replace the authority

Before the authority's three years are over, stop `serve`. In a new folder, run the commands of step 1. Copy
the new `server.key`, `server.pem` and `ca.pem` over the old ones in `db/` on the database machine, run the
`chmod` and `chown` lines of step 2 for them, and reload as above. Give the ledger the new `ca.pem` (step 5)
and start `serve`.

## Backup

The commands of [Backup and restore](backup-restore.md) run inside the container with
`docker exec -u postgres db`. Copy the result out of the container and off the machine. Keep `db/` with it,
and encrypt it like the backup: it holds the server's key and the superuser's password.
