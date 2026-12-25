# Running serve with the platform core

This page takes a ledger from an empty database to a `serve` that the platform core knows. What each
variable means, the rules the files have to keep and the exit codes are in the executable's help, which
works offline and is the reference:

```
docker run --rm magntre-ledger:<commit> serve --help
```

Checked by hand with the core at commit `aca42a231e7d`, PostgreSQL 19.0, Npgsql 11.0.0 and OpenSSL 3.5. Section 6,
Kubernetes, was checked with the core at commit `40ba93dea8c8` and k3s v1.38.0-rc3. The core has no releases
yet, and no other commit has been checked. The steps of section 3 for a core that already has its authorities
have not been run.

## 1. What has to exist first

- The database and its two roles, as `migrate --help` says, reachable as
  [Setting up PostgreSQL authentication](postgres-setup.md) describes.
- A running platform core, set up as
  [its operator page](https://github.com/magntre/core/blob/aca42a231e7d/docs/operator/README.md) says.
- The ledger's image, built from a commit as the
  [README](https://github.com/magntre/ledger#container-image) says.

The image runs as user 1654, so that user has to be able to read what you mount. The examples mount a folder
of files at `/pki`.

## 2. Migrate the database

`migrate` gets a folder and an environment file of its own. Make the folder `migrator/`, copy the certificate
of the database's authority into it as `database-ca.pem`, and write the migration role's password file there
as `migrator.pgpass`. The environment file is `migrator.env`:

```ini
MAGNTRE_MIGRATOR_CONNECTION=Host=db.example.org;Database=ledger;Username=magntre_migrator;Root Certificate=/pki/database-ca.pem
PGPASSFILE=/pki/migrator.pgpass
```

```sh
chmod 755 migrator
chmod 644 migrator/database-ca.pem
sudo chown 1654:1654 migrator/migrator.pgpass
sudo chmod 400 migrator/migrator.pgpass
docker run --rm --read-only --env-file migrator.env -v "$PWD/migrator:/pki:ro" magntre-ledger:<commit> migrate
```

Keep these out of the environment of `serve`, which refuses to start while a migration variable is set.

## 3. Certificates

The server needs its certificate and key, and three authorities that must be separate: the one that
issues the server certificates of plugins, the ledger's among them (`server-ca`), the one that issues
caller certificates (`caller-ca`) and the one that issued the core's server certificate (`core-ca`).

With a core that is already running, read what follows the commands before you run them.

On a machine of your own with OpenSSL 3.5 or later, in a folder outside any repository, with the ledger's
host name in the first line:

```sh
host=ledger.example.org
umask 077
mkdir ca pki

authority() {
  openssl genpkey -algorithm ML-DSA-87 -out "ca/$1.key"
  openssl req -x509 -key "ca/$1.key" -days 1095 -subj "/CN=$1" \
    -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign -out "pki/$1.pem"
}

authority server-ca
authority caller-ca
authority core-ca

openssl genpkey -algorithm ML-DSA-87 -out pki/server.key
openssl req -new -key pki/server.key -subj "/CN=$host" -out ca/server.csr
printf 'keyUsage=digitalSignature\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:%s\n' "$host" > ca/server.ext
openssl x509 -req -in ca/server.csr -CA pki/server-ca.pem -CAkey ca/server-ca.key -CAcreateserial \
  -CAserial ca/server-ca.srl -days 90 -extfile ca/server.ext -out pki/server.pem

chmod 755 pki
chmod 644 pki/*.pem
chmod 400 pki/server.key
```

A core set up as
[its page](https://github.com/magntre/core/blob/aca42a231e7d/docs/operator/README.md#making-the-certificates) says
has all three already, under other names:

| Here | On the core's page |
| --- | --- |
| `server-ca` | `plugin-ca`, not the core's `server-ca` |
| `caller-ca` | `caller-ca` |
| `core-ca` | the core's `server-ca` |

The keys of those authorities stay where they are. Run `mkdir ca pki`, and copy the certificates `plugin-ca.crt` to
`pki/server-ca.pem`, `caller-ca.crt` to `pki/caller-ca.pem` and the core's `server-ca.crt` to `pki/core-ca.pem`. Then
run the commands above without the `mkdir` line, the three `authority` lines and `openssl x509`. Sign the request
as the core's page does for a target: copy `ca/server.csr` and `ca/server.ext` to the host that keeps
`plugin-ca.key`, run there the line below, and copy `server.pem` back to `pki/`, with mode 644.

```sh
openssl x509 -req -in server.csr -CA plugin-ca.crt -CAkey plugin-ca.key -days 90 -extfile server.ext -out server.pem
```

- The authorities made here last three years and the server certificate 90 days. The log warns before a certificate
  ends.
- `ca/` holds the keys of the authorities made here. Keep a copy somewhere safe, since renewing needs them, and never
  put it on the machine that runs the ledger.
- To renew the server certificate, set `host` again, run the `openssl req`, `printf` and `openssl x509` lines
  where `ca/` is, and give the ledger the new `pki/server.pem`. With the core's
  authorities, sign the new request on their host as above.
- Nothing checks whether a certificate was revoked. To stop trusting a leaked caller key, replace the
  caller authority.
- A changed file takes a restart of the ledger.

Copy the certificate of the database's authority to `pki/database-ca.pem`.

## 4. The core's configuration

Make a secret for the ledger as the core's page says under
[Credentials](https://github.com/magntre/core/blob/aca42a231e7d/docs/operator/README.md#credentials),
save it as `pki/core.secret`, and put its digest in the core's file. These are the ledger's entries there:
the target, and the caller that registers it.

```json
{
  "targets": [
    {
      "name": "ledger",
      "address": "ledger.example.org:8443",
      "registeredBy": "ledger-service",
      "scopes": ["ledger.read", "ledger.post", "ledger.accounts", "ledger.ledgers", "ledger.lock"],
      "certificateOnly": ["ledger.lock"],
      "separate": [{ "scopes": ["ledger.lock"], "from": ["ledger.post"] }]
    }
  ],
  "callers": [
    {
      "name": "ledger-service",
      "secrets": ["<digest of the secret>"]
    }
  ]
}
```

A caller granted `ledger.read` for a tenant sees every account balance in every ledger of that tenant, with
each account's `external_id`, and every line of every account with its entry's `external_id`. A grant
cannot be limited to ledgers or accounts yet.

A caller granted `ledger.post` for a tenant can move money in every account of every ledger of that tenant.
Grant it only to a plugin that is trusted with all of them.

A caller granted `ledger.lock` for a tenant can close the periods of every ledger of that tenant: no entry can
be posted on or before the date it locks, by any caller. Nothing reopens a lock. Only a restore of the database
from a backup taken before it removes one, along with everything appended since.

| In the core's file | In the environment of `serve` |
| --- | --- |
| `issuer` | `MAGNTRE_CORE_ISSUER` |
| `targets[].name` | `MAGNTRE_TARGET_NAME` |
| `targets[].address` | None. It is where callers reach the ledger, by a name in its certificate, not `MAGNTRE_LISTEN` |
| `server.callerCAs` | The authority of `MAGNTRE_TLS_CALLER_CA` |
| The authority of `server.certificate` | `MAGNTRE_CORE_CA` |

A plugin that is to call the ledger is another caller there, with a grant of the target `ledger` for its tenants
and for the scopes it needs, `ledger.ledgers` to create a ledger and `ledger.accounts` to create an account.
Each tenant it is granted has to be a UUID in lower case, such as `3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f`: the
ledger refuses a call for any other.

The ledger writes a caller's `name` into every ledger, account, entry and period lock that the caller creates,
and neither an entry nor a lock can be changed. Name a caller after its program, never a person, and never give
the name of a removed caller to another program.

[Reload the core](https://github.com/magntre/core/blob/aca42a231e7d/docs/operator/README.md#reloading)
to apply the change.

`certificateOnly` and `separate` are the marks on `ledger.lock` that `serve --help` asks for. They limit who can be
granted it. They do not protect it from whoever holds the ledger's secret, who decides what each scope holds.
The ledger also locks only for a caller that its own configuration names, in `MAGNTRE_LOCK_CALLERS`: the callers'
names, the token's `sub`, separated by commas. Unless you set it, nobody can lock. The grant alone is not enough,
because whoever holds the ledger's secret decides what each scope holds, and could register the lock method under
`ledger.post`. That secret cannot change the ledger's configuration. A change to the variable takes a restart.

The ledger itself also refuses a lock whose token lists `AppendEntry`, or is not bound to a certificate. So the
caller that closes periods has a certificate. The ledger cannot tell whether one program holds two callers.

It counts each refusal of a lock for its token or its caller in `magntre.ledger.lock.refusals`, by the code the caller
got, and logs that code, the caller's `sub`, the tenant and the token's `jti` at most once a second for each code,
with the number of lines left out before.

## 5. Run serve

The environment file `ledger.env`:

```ini
MAGNTRE_SERVER_CONNECTION=Host=db.example.org;Database=ledger;Username=magntre_server;Root Certificate=/pki/database-ca.pem
PGPASSFILE=/pki/server.pgpass
MAGNTRE_LISTEN=0.0.0.0:8443
MAGNTRE_TLS_CERTIFICATE=/pki/server.pem
MAGNTRE_TLS_KEY=/pki/server.key
MAGNTRE_TLS_SERVER_CA=/pki/server-ca.pem
MAGNTRE_TLS_CALLER_CA=/pki/caller-ca.pem
MAGNTRE_CORE_ADDRESS=core.example.org:8443
MAGNTRE_CORE_CA=/pki/core-ca.pem
MAGNTRE_CORE_SECRET_FILE=/pki/core.secret
MAGNTRE_CORE_ISSUER=core.example
MAGNTRE_TARGET_NAME=ledger
```

The server role's password file goes to `pki/server.pgpass`. Copy `pki/`, never `ca/`, and `ledger.env` to
the machine that runs the ledger. There the key, the secret and the password file go to user 1654, with no
permission for anyone else:

```sh
chmod 755 pki
chmod 644 pki/*.pem
sudo chown 1654:1654 pki/server.key pki/core.secret pki/server.pgpass
sudo chmod 400 pki/server.key pki/core.secret pki/server.pgpass
docker run --detach --name ledger --restart unless-stopped --read-only --env-file ledger.env -v "$PWD/pki:/pki:ro" -p <address>:8443:8443 magntre-ledger:<commit>
```

To see that the database fits before `serve` starts, or afterwards, run `check` with the same environment and
files:

```sh
docker run --rm --read-only --env-file ledger.env -v "$PWD/pki:/pki:ro" magntre-ledger:<commit> check
```

In `-p`, `<address>` is one of the machine's addresses that only callers reach: the port must not be reachable
from untrusted hosts. `--restart` starts the server again when it ends, for example because the database was
not ready.

## 6. Kubernetes

The files of a secret volume belong to root: user 1654 cannot read one that only its owner may read, and
`fsGroup` adds a group permission, which the ledger refuses. From Kubernetes 1.38 the volume can name the
owner, in a field that is beta there.

Push the image of step 1 to a registry that the cluster pulls from. Run `migrate` as step 2 does, from a
machine with Docker that reaches the database: running it inside the cluster is not covered here. For `serve`, leave out the commands of step 5, since the volume sets the owner
and the mode, and make a secret and a config map:

```sh
kubectl create secret generic ledger-pki --from-file=pki
kubectl create configmap ledger-env --from-env-file=ledger.env
```

What follows is the pod's `spec`, as in the `template` of a Deployment. The container takes its variables from
the config map, and `fsGroup` is left out. Callers reach the pod through a Service on port 8443, by a name in
the certificate; keep that Service inside the cluster.

```yaml
spec:
  securityContext:
    runAsUser: 1654
    runAsNonRoot: true
  volumes:
    - name: pki
      secret:
        secretName: ledger-pki
        defaultUser: 1654
        defaultMode: 0400
  containers:
    - name: ledger
      image: your-registry/magntre-ledger:your-commit
      envFrom:
        - configMapRef:
            name: ledger-env
      securityContext:
        readOnlyRootFilesystem: true
        allowPrivilegeEscalation: false
        capabilities:
          drop: ["ALL"]
      volumeMounts:
        - name: pki
          mountPath: /pki
          readOnly: true
```

After a file changes, replace the secret and restart the pods:

```sh
kubectl create secret generic ledger-pki --from-file=pki --dry-run=client -o yaml | kubectl replace -f -
```

Earlier versions of Kubernetes are not covered here.

## 7. Check that it worked

The log, `docker logs ledger` or `kubectl logs`, has both of these lines:

```
Ready: a usable key set of the platform core is held.
The platform core accepted the registration of target ledger.
```

The first says only that the ledger has the core's keys, and the second that the core accepted the
registration. The core accepts it even when its file lacks some of the scopes, and the log then says that it
`ignores these scopes`.

[The contract](https://github.com/magntre/ledger/blob/main/docs/plugins/README.md) says what a plugin can call.

| In the output | What to change |
| --- | --- |
| `gives its group or others a permission` | The permissions of that file. In Kubernetes, remove `fsGroup` |
| `Access to the path` and `is denied` | The owner of the file named, which has to be user 1654 |
| `with the platform core failed with status` | Read its `Cause`. Check the core's address and `core-ca`, the digest and `registeredBy` in the core's file, and that the core was reloaded |
| `ignores these scopes` | The target's `scopes` in the core's file |

To check later that it still answers, ask it:

```sh
docker exec ledger dotnet /app/Magntre.Ledger.Server.dll status
```

`status` makes a TLS handshake with `serve` and passes, with exit 0, when the certificate of
`MAGNTRE_TLS_CERTIFICATE` is what comes back and is within its dates. It does not show that calls succeed: the
two log lines and `check` say more. It is for a person or a monitor to read. Do not let its failure restart
`serve` or take it out of service: it also fails while all the connections are in use, and after the
certificate file is replaced until `serve` is restarted.

Everything else is in `serve --help` and `status --help`, and the order of an upgrade in `migrate --help`.
