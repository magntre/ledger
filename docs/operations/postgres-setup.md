# Setting up PostgreSQL authentication

This page covers how the two roles of the ledger prove who they are to PostgreSQL: TLS, `pg_hba.conf`,
a password file, a client certificate, and container secrets. What the roles are, the statements that
create them, the environment variables and the exit codes are in the executable's help, which works
offline and is the reference:

```
Magntre.Ledger.Server migrate --help
Magntre.Ledger.Server check --help
```

Checked by hand with PostgreSQL 19.0 and Npgsql 11.0.0, the versions this build uses. PostgreSQL 19 is
the only supported version.

## What the ledger expects

- The connection uses TLS, and the ledger checks the server's certificate and host name. This is what
  it does when the connection string leaves `SSL Mode` out (`SSL Mode=VerifyFull`).
- No password is ever in a connection string. The ledger refuses a string that has one.
- The TLS key exchange group is MLKEM1024, and the ledger offers no other. PostgreSQL has to list it in
  `ssl_groups`, and both the database server and the ledger's machine need OpenSSL 3.5 or later.

Leave `SSL Mode` out of the connection string, or set it to `VerifyFull`. The ledger refuses every other
value, including plaintext, and stops with exit code 2.

## 1. TLS on the server

Give PostgreSQL a certificate whose subject alternative names include the host name your clients put
in `Host=`, signed by a certificate authority the clients trust.

```
ssl = on
ssl_cert_file = '/etc/postgresql/tls/server.crt'
ssl_key_file = '/etc/postgresql/tls/server.key'
password_encryption = 'scram-sha-256'
ssl_groups = 'MLKEM1024:X25519:prime256v1'
```

The default `ssl_groups` of PostgreSQL 19, `X25519:prime256v1`, has no group that the ledger offers, so
the handshake fails until MLKEM1024 is added. On a server that is already running, add it and reload
before you upgrade the ledger. The two other groups are for other clients of the same server. If every
client offers MLKEM1024, list it alone, and the server refuses any other group. `psql` in the PostgreSQL
19.0 image does not offer it as installed, so check `psql` and backup tools before you do that.

If the authority is private, give the clients its certificate with `Root Certificate=<file>` in the
connection string (below). If the certificate's names do not include the host name, the connection
fails.

## 2. pg_hba.conf

PostgreSQL uses the first line that matches, so these lines go before any `host` line that the
packaging or the container image adds. Replace `ledger` with your database name, and replace `all` in the
address column (the fourth) of the two `hostssl` lines with the addresses the ledger's hosts connect
from.

```
hostnossl  ledger  all               all  reject
hostssl    ledger  magntre_migrator  all  scram-sha-256
hostssl    ledger  magntre_server     all  scram-sha-256
```

The first line refuses every network connection to the database that does not use TLS, so nobody can
fall back to plaintext. Reload the configuration, then check that a plaintext attempt fails:

```
psql "host=db.example.org user=magntre_server dbname=ledger sslmode=disable"
```

```
psql: error: connection to server at "db.example.org" (203.0.113.10), port 5432 failed: FATAL:  pg_hba.conf rejects connection for host "203.0.113.20", user "magntre_server", database "ledger", no encryption
```

## 3. Passwords

Connect to the server as an administrator and set each password with `\password`. `psql` hashes it on
your machine, so the password does not reach the server log or your shell history. Use a different
password for each role.

```
\password magntre_migrator
\password magntre_server
```

Do not use `ALTER ROLE ... PASSWORD 'text'`: the text lands in the shell history and can land in the
server log.

## 4. The password file

The ledger reads the password from a password file in the `pgpass` format, one line per role:

```
db.example.org:5432:ledger:magntre_migrator:the-migration-password
db.example.org:5432:ledger:magntre_server:the-server-password
```

The host and the database must be the ones in the connection string, or no line matches and the
connection fails with `No password has been provided`. Write `\:` for a colon and `\\` for a backslash
in a password. Keep the file readable by the account that runs the command only (`chmod 600`), and
point to it with `PGPASSFILE`. Never put the password in `PGPASSWORD`: the environment is visible to
anything that can read the process.

```
export PGPASSFILE=/etc/magntre/migrator.pgpass
export MAGNTRE_MIGRATOR_CONNECTION='Host=db.example.org;Database=ledger;Username=magntre_migrator;Root Certificate=/etc/magntre/ca.crt'
Magntre.Ledger.Server migrate
```

`Root Certificate` is only needed when the server's certificate authority is not one the machine
already trusts. The server gets its own file and its own variable, and no
`MAGNTRE_MIGRATOR_*` variable:

```
export PGPASSFILE=/etc/magntre/server.pgpass
export MAGNTRE_SERVER_CONNECTION='Host=db.example.org;Database=ledger;Username=magntre_server;Root Certificate=/etc/magntre/ca.crt'
Magntre.Ledger.Server check
```

## 5. A client certificate instead of a password

The role proves itself with a certificate, and there is no password to store. Give PostgreSQL the
authority that signs client certificates, and use the `cert` method for the role. The certificate's
common name must be the role's name.

```
ssl_ca_file = '/etc/postgresql/tls/ca.crt'
```

```
hostnossl  ledger  all               all  reject
hostssl    ledger  magntre_migrator  all  cert
hostssl    ledger  magntre_server    all  scram-sha-256
```

Issue the role a certificate, for example with `openssl` against your own authority:

```
openssl req -new -nodes -newkey ec -pkeyopt ec_paramgen_curve:P-256 \
  -subj "/CN=magntre_migrator" -keyout migrator.key -out migrator.csr
openssl x509 -req -in migrator.csr -CA ca.crt -CAkey ca.key -CAcreateserial -days 90 -out migrator.crt
chmod 600 migrator.key
```

```
export MAGNTRE_MIGRATOR_CONNECTION='Host=db.example.org;Database=ledger;Username=magntre_migrator;Root Certificate=/etc/magntre/ca.crt;SSL Certificate=/etc/magntre/migrator.crt;SSL Key=/etc/magntre/migrator.key'
Magntre.Ledger.Server migrate
```

The key file must not have a passphrase: the ledger refuses one in the connection string. Protect it as
you would the password file. A certificate expires: renew it before its end date, or the next
`migrate` fails to connect.

## 6. Containers and secrets

No image of the ledger is published: build it from a commit, as the
[README](https://github.com/magntre/ledger#container-image) says. It runs as user 1654, so that user has to be
able to read the files you mount.

Mount the password file (or the key and certificate) as a secret, and point to it. A secret is a file
in the container and not an environment variable, which is the reason to use one. Each container gets
only its own role's secret.

```yaml
services:
  migrate:
    image: your-registry/magntre-ledger-server:your-version
    command: ["migrate"]
    environment:
      MAGNTRE_MIGRATOR_CONNECTION: Host=db.example.org;Database=ledger;Username=magntre_migrator;Root Certificate=/run/secrets/db-ca
      PGPASSFILE: /run/secrets/migrator-pgpass
    secrets: [migrator-pgpass, db-ca]

secrets:
  migrator-pgpass:
    file: ./secrets/migrator.pgpass
  db-ca:
    file: ./secrets/ca.crt
```

A secret file is often readable by everyone in the container. The ledger reads it anyway, but `psql`
ignores a password file that others can read, so restrict the file where your platform lets you. A file
that only its owner may read has to belong to user 1654. In Kubernetes, mount the secret as a volume and
set `PGPASSFILE` to the path in the same way.

## When it fails

| Message | Cause |
| --- | --- |
| `ssl/tls alert handshake failure` | The server's `ssl_groups` does not list MLKEM1024. |
| `the TLS rules could not be applied` | The machine that runs the command is not Linux or has no OpenSSL 3.5 or later. The rest of the line says what failed. |
| `The remote certificate was rejected` | The certificate authority is not trusted (add `Root Certificate`), or the host name is not in the certificate's names. |
| `28P01 password authentication failed` | The password in the file is wrong, or the role has no password. |
| `No password has been provided but the backend requires one` | No line of the password file matches the host, port, database and role. |
| `28000 connection requires a valid client certificate` | The role uses the `cert` method and the connection string has no `SSL Certificate` and `SSL Key`. |
| `pg_hba.conf rejects connection ... no encryption` | A plaintext attempt was refused, which is what step 2 sets up. |
