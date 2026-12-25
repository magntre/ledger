# Operating the Magntre ledger

These pages are for whoever runs the ledger: they are published on the documentation site and kept in
this folder with the code. The ledger is one executable, `Magntre.Ledger.Server`, and its help is the
reference for the commands, so it works offline:

```
Magntre.Ledger.Server --help
Magntre.Ledger.Server serve --help
Magntre.Ledger.Server migrate --help
Magntre.Ledger.Server check --help
```

The help says which roles and which database must exist and gives the statements that create them, the
environment variables, the order of an upgrade and the meaning of every exit code. The pages here hold
only what is too long for the help or changes faster than the executable.

- [Setting up PostgreSQL authentication](postgres-setup.md): TLS, `pg_hba.conf`, a password file or a
  client certificate, and container secrets.
- [Running PostgreSQL in a container](database-container.md): a database authority and server certificate,
  and a PostgreSQL that accepts the ledger over TLS only.
- [Running serve with the platform core](serve-setup.md): certificates, the core's configuration,
  containers and Kubernetes.
- [Resource needs](resource-needs.md): memory, CPU, disk and connections, as measured.
- [Backup and restore](backup-restore.md): what to keep, how to restore it, and what callers have to do
  afterwards.

PostgreSQL 19 is the only supported version. Until the first release, these pages describe the
development version.
