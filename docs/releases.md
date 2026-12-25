# Releases

There is no release yet. Until 0.1 the schema and `/proto` change freely, and nothing is promised.

## Versions

Versions are numbered major, minor, patch, and a release is a tag `vX.Y.Z` on `main`. It ships as source with a
Dockerfile (ADR 0031). What a release may change is in [ADR 0006](architecture/adr/0006-additive-within-a-major-for-the-schema-and-proto.md):
before 1.0 each `0.x` may break the one before, and a patch release only adds.

## Support before 1.0

- Only the latest release gets fixes.
- To go back to an earlier release, restore a backup taken before the upgrade
  ([backup and restore](operations/backup-restore.md)). Migrations only go forward.

Both are decided again for 1.0.

## Making a release

1. Commit the baseline that the migration check compares with
   ([ADR 0047](architecture/adr/0047-how-a-release-is-made-and-checked.md)):
   `(cd src/Magntre.Ledger.Persistence/Migrations && sha256sum 2*.cs) > tests/Magntre.Ledger.Persistence.Tests/released-migrations.sha256`.
   With it, the database test of the upgrade runs, so the journal rows it writes have to fit that release's schema.
2. Check the release end to end with one commit of the platform core, and name it in the notes.
3. Tag the commit and publish the notes as the GitHub release of the tag.

## Release notes

Keep every heading, and write "None" under one with nothing to say.

```markdown
## Breaking changes
What no longer works, and what a plugin or an operator has to do.

## Behaviour changes
Statuses, refusal reasons, defaults, ordering, and what counts as a repeat.

## Migrations
The migrations in this release, and any that takes long on a large journal.

## Upgrade
1. Note the commit that the running build was made from, and stop every server.
2. Take a backup and verify it, as the backup and restore page says.
3. Run `migrate` with the new build. If it fails, fix what it names and run it again, or go back.
4. Start the new build and check that it serves.

## Going back
Restore the backup of the upgrade, with the build of the noted commit, as the backup and restore page says.
Everything written since is lost.

## Checked with
The commit of the platform core this release was checked with.
```
