<!-- BEGIN Lunapack agent instructions -->
{{ if title != "" }}
# {{ title }}
{{ else }}
<!-- markdownlint-disable MD041 -->
{{ end }}
This file tells coding agents how to work in this repository. It is the one
place for these rules. A file for a single tool, such as `CLAUDE.md`, only
points here.

## Work in this repository
{{ if rootTasks }}
Run the tasks from the repository root with PowerShell 7 (`pwsh`):

- `./init.ps1` prepares a fresh clone.
- `./format.ps1` formats files in place.
- `./lint.ps1` checks files without changing them.
- `./test.ps1` runs the automated tests.

Run `./format.ps1`, `./lint.ps1`, and `./test.ps1` before you say that a
change is complete.
{{ else }}
Read `README.md` first, and use the commands that it names to build, format,
lint, and test. Run the lint and test commands before you say that a change
is complete.
{{ end }}
- Keep a change to what was asked. Propose a larger clean-up as a change of
  its own.
- Say what you checked and what you did not check. Never report a check as
  passed when you did not run it.
- Never make a check pass by weakening it. Do not skip or delete tests, hide
  warnings, or loosen a configuration.
- Never commit a secret, and never print one.

## Commits and pull requests

- Follow the commit message rules of this repository. When it has none,
  write a short subject in the imperative, and give the reason in the body.
- A pull request has one purpose. Say what changed, why, and how you checked
  it.

## Ask first

Stop and ask a person before you do one of these things:

- Read a file that holds secrets, such as `.env`, a key, or a token.
- Change something outside the working tree, such as branch protection,
  pipeline settings, a cloud resource, or a package registry.
- Delete data, rewrite Git history, force a push, or run another command
  that cannot be undone.
- Add a dependency. Name its version, its purpose, and its license, and
  check that the package is the one you mean.

## Project rules

Rules that hold only for this repository go below this section, in this
file. Rules for one folder go into an `AGENTS.md` file in that folder.

<!-- END Lunapack agent instructions -->
