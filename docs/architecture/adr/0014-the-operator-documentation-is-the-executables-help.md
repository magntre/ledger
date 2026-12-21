# 0014: The operator documentation is the executable's help

Status: accepted (2026-12-21), partly superseded by 0015 (the help is not the only operator documentation: the setup recipes are on a site)

## Context

ADR 0007 gave the core one executable with two commands, `migrate` and `check`, and
said the project ships an executable and documents: each operator runs it with their
own tooling, mostly in containers. The only text an operator could read when running a
command was a usage message, printed on a wrong argument to standard error with exit
code 2. `--help` was a wrong argument, and the message did not say what has to exist
before `migrate` or what to do after a failure.

## Decision

- The operator documentation is the executable's help. There is no separate manual
  page, site or markdown file that an operator has to find while using the command.
- `--help`, `-h` and `help` print a top page, and `migrate --help`, `migrate -h`,
  `check --help` and `check -h` print the page of that command. Help goes to standard
  output and exits 0.
- Help does not depend on the environment: no variable is parsed or checked, so it works
  with an empty environment and with the migration variables set. It opens no connection,
  takes no lock and never runs a command.
- Any other arguments print a short usage to standard error, exit 2 and point to
  `--help`. The usage never repeats an argument, which could be a secret.
- The pages are plain text files in `src/Magntre.Core.Server/Help/`, embedded in the
  executable at build time, so they travel with the binary: in an image, in a tarball
  and in a package. A `{{name}}` in a page is replaced when it is printed, with a
  variable name, the default timeout or the table of exit codes, taken from the
  constants in the code. A placeholder without a value, or a page missing from the
  build, is an error, and a test prints every page.
- Each page lists only the exit codes of its own command.
- Tests check that each page names its variables and exit codes and that every exit
  code of the command line is on some page. The prose is not tested and is reviewed.
- A change to a command, an environment variable, an exit code or a step of the upgrade
  updates the help in the same pull request.
- Printing help is not a change to the exit codes of ADR 0007: a command still exits
  as it did, and only the help forms exit 0 without running one.

## What this does not decide

- A man page. The text files are a source from which one can be generated, when the
  first package is built (a deb, for example) and the converter has been chosen. A
  container image has no use for one, since slim images carry no `man`.
- A site, a Dockerfile or a package. Each has decisions of its own.
- Backups, zero-downtime upgrades and the server host (ADR 0007). The pages say what
  is built.

## Consequences

- A wrong argument prints less than it did: the short usage and a pointer to `--help`,
  without the variables and exit codes.
- The help is English only.
- A missing page or a placeholder typo is found by the tests, not by the compiler.

## Alternatives considered

- A markdown page in `docs/`. An operator running a command does not go and open a file.
- A GitHub Pages site. It needs a generator and a CI job, and pays off only with many
  pages.
- A man page only. It reaches an operator only when a package installs it, and nothing
  ships as a package yet.
- The text as strings in C#. Prose in code needs escaping and reads badly in a diff.
- A command-line library such as `System.CommandLine`. Two fixed commands with no
  options do not need it, it does not write the prose, and a new package needs a
  stated reason and a licence check.
