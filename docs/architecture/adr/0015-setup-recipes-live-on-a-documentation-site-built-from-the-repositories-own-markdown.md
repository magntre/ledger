# 0015: Setup recipes live on a documentation site built from the repositories' own markdown

Status: accepted (2026-12-21), partly superseded by 0016 (the core refuses `SSL Mode` values weaker than `VerifyFull`)

## Context

ADR 0014 made the executable's help the operator documentation and turned down a site, because a
site needs a generator and a CI job and pays off only with many pages. Two things changed. How the
two roles authenticate (TLS, `pg_hba.conf`, a password file, a client certificate, container
secrets) is a recipe of several pages that changes with PostgreSQL and is too long for a help page.
And more repositories are planned (a user interface, in-house plugins) whose operators should find
documentation with one look, without the core repository carrying Node tooling.

## Decision

- The operator documentation is two things. The help stays the command reference and works offline:
  the roles and the statements that create them, what the migration role must not have, the
  environment variables, the order of an upgrade and every exit code. A site holds the setup recipes
  that are too long for the help or change faster than the executable, starting with PostgreSQL
  authentication. A fact is in one of the two places, never both.
- The pages are markdown in `docs/operations/`, in this repository, next to the code they describe.
  A separate public repository, `magntre/magntre.github.io`, builds the site (Astro Starlight,
  GitHub Pages) and pulls the folders of the repositories on its source list at build time, every day
  and on every change to it. This repository holds no site tooling. Only repositories of the
  organisation are sources, and plugins from outside it are never published there. Only operator
  pages are published.
- The address a released executable prints is a promise. The guide is at
  `https://magntre.github.io/core/operations/postgres-setup/`: the mount is the folder name, so
  another folder of this repository can be added later without moving a page. The address is a
  constant in the server project, the help prints it, and a test checks that the page exists. The
  docs repository fails its build when a promised address is missing, and a renamed page gets a
  redirect there. The "latest" address never moves; versioned copies, if wanted, are added beside it
  and are decided before the first release.
- The page contract is what keeps a page working on GitHub and on the site. A page starts with a
  `# Title` line and has no front matter. It has no raw HTML outside code, and uses fenced code
  blocks. Its links are relative and lead to a page or image in the same folder, or are `https:`,
  `mailto:` or `#fragment` links. File names are lowercase letters, digits and hyphens. There are no
  symbolic links, no email address and no home directory path. The docs repository's validator is the
  authority and fails the whole run on a breach, so the last good site keeps serving. A test in this
  repository applies the same rules to `docs/operations/`, so a breach fails the pull request here.
- A recipe is checked by hand against a throwaway PostgreSQL with TLS and SCRAM before it is
  published, and the page names the PostgreSQL and Npgsql versions it was checked with.
- PostgreSQL 19 is the only supported version, and the help and the pages say so.
- Until the first release the pages describe the development version, and every page of the site
  says which commit it was built from.

## What this does not decide

- Versioned docs and a custom domain, before the first release.
- A man page, a Dockerfile or a package (ADR 0014).
- Whether the core refuses `SSL Mode` values weaker than the default. The guide tells operators not
  to set them, and the core still accepts them.
- A CI job that builds a TLS and SCRAM cluster to test the guide.
- Pages for plugin authors, or for the ADRs and the domain rules.

## Consequences

- The offline help is enough to set up roles and run the commands. An operator who needs the
  authentication recipe needs the network, once.
- Two repositories change together when a page moves. The docs repository's validator and this
  repository's test can drift apart, and the validator wins.
- A page reaches the site up to a day after it merges, and describes the repository's `main`.
- The guide can be wrong for a PostgreSQL or Npgsql version it was not checked with, which is why the
  versions are on the page.

## Alternatives considered

- Everything in the help. It works offline, but the recipes would grow the help beyond what a
  terminal page can carry, and they change independently of the binary.
- Markdown in this repository linked from the help. An operator who runs a command should not be sent
  to browse source files.
- Site tooling in this repository. It would add Node to a .NET repository and give each repository its
  own site and look.
- A different site generator. Starlight was chosen for its look and built-in search, and because the
  pages are plain markdown with no front matter, the generator can be replaced without touching them.
- Rebuilding the site from a message sent by each repository's CI. It needs a token in every
  repository, and a daily build is enough for now.
