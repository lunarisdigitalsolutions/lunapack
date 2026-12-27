# agent-instructions

Makes `AGENTS.md` the one file with instructions for coding agents. The pack
adds a short section of general rules to it, an import to `CLAUDE.md`, and a
pointer to `.github/copilot-instructions.md`. The rules are in `AGENTS.md`
only.

```powershell
luna install agent-instructions@1.0.0
```

Instructions ask an agent to do something. They do not stop it. A rule that
must hold belongs in a permission setting, a hook, or a check.

## What it installs

| File                              | Adds                                                             |
| --------------------------------- | ---------------------------------------------------------------- |
| `AGENTS.md`                       | A section with general rules for coding agents.                  |
| `CLAUDE.md`                       | A section with the one line `@AGENTS.md`.                        |
| `.github/copilot-instructions.md` | A section with two sentences that tell Copilot to read the file. |

Each section is between an HTML comment that starts with `BEGIN Lunapack
agent instructions` and one that starts with `END Lunapack agent
instructions`. The sections in `CLAUDE.md` and in the Copilot file also have
a comment that turns off the markdownlint rule MD041, because a file that
holds only an import has no heading. The section in `AGENTS.md` has this
comment only when you pass no title.

The section in `AGENTS.md` has about 50 lines:

- **Work in this repository.** Which commands to run, to keep a change to
  what was asked, to say what was checked, never to weaken a check, and
  never to commit or print a secret.
- **Commits and pull requests.** Follow the commit rules of the repository,
  and give a pull request one purpose.
- **Ask first.** Stop before reading a file with secrets, changing something
  outside the working tree, running a command that cannot be undone, or
  adding a dependency.
- **Project rules.** Where your own rules go.

### After the install

Add the rules of your repository to `AGENTS.md`, below the line
`<!-- END Lunapack agent instructions -->`. Rules for one folder go into an
`AGENTS.md` file in that folder. Keep the files short, because agents read
them in every session.

## Parameters

| Parameter        | Type   | Required | Default | Effect                                                                                          |
| ---------------- | ------ | -------- | ------- | ----------------------------------------------------------------------------------------------- |
| `title`          | string | No       | None    | Adds `# <title>` as the first line of the section. Without it, the section has no title.        |
| `claudeImport`   | bool   | No       | `true`  | Adds the section to `CLAUDE.md`.                                                                |
| `copilotPointer` | bool   | No       | `true`  | Adds the section to `.github/copilot-instructions.md`.                                          |
| `rootTasks`      | bool   | No       | `false` | Names `./init.ps1`, `./format.ps1`, `./lint.ps1`, and `./test.ps1`, and installs these scripts. |

### When to pass a title

A plain install adds no title. That is right for an `AGENTS.md` that is
already there and has a title: the file keeps its one title.

Pass `title` when the pack creates `AGENTS.md`, so that the new file starts
with a title:

```powershell
luna install agent-instructions@1.0.0 -p title="Agent instructions"
```

Decide at the install. Luna does not install a pack a second time, so a
parameter cannot be added later. To give the file a title after the
install, write it by hand as the first line of `AGENTS.md`, above the
section.

A new `AGENTS.md` without a title still passes markdownlint, because the
section then has a comment that turns off the rule MD041. A composite pack
that includes this pack can set the title for you.
[`starter-repository`](starter-repository.md) passes the project name on as
the title.

### `rootTasks`

Without `rootTasks`, the section tells the agent to read `README.md` and to
use the commands that it names. With `rootTasks=true`, the pack depends on
[`repository-tasks`](repository-tasks.md), so the scripts that the section
names exist. The dependency is a choice, because the section must not name
commands that a repository does not have, and a repository with its own
build commands should not get six scripts for a sentence.

## How it shares the files

All three files are shared files. The pack uses the `section` merge method,
so a file that is already there keeps its content and gets the section at
the end. Other packs can add their own sections to `AGENTS.md` in the same
way. See [Share files between packs](../../explanation/shared-files.md).

An existing `CLAUDE.md` keeps its notes and gets the import. An existing
Copilot file keeps its instructions and gets the pointer.

"Keeps its content" is about the text. Luna writes a file that it merges
with LF line endings, so an existing file with CRLF line endings has LF
afterwards.

When your `CLAUDE.md` already has a line `@AGENTS.md`, install with
`-p claudeImport=false`. The pack does not look for an import that is
there, and would add a second one.

## Which tools read which file

Checked against the vendor documentation on 25 December 2026. A statement
with its own date was checked on that date.

| Tool                                                                                | Reads `AGENTS.md` on its own                                                           |
| ----------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------- |
| Claude Code                                                                         | From version 2.1.277, and only when no `CLAUDE.md` or `CLAUDE.local.md` is in the way. |
| Copilot cloud agent, Copilot CLI                                                    | Yes.                                                                                   |
| Copilot code review on GitHub.com                                                   | Yes.                                                                                   |
| Copilot Chat in Visual Studio Code                                                  | Yes.                                                                                   |
| Copilot Chat on GitHub.com, in Visual Studio, JetBrains IDEs, Eclipse, and Xcode    | Not listed. These read `.github/copilot-instructions.md`.                              |
| Copilot code review in Visual Studio Code, Visual Studio, JetBrains IDEs, and Xcode | Not listed. These read `.github/copilot-instructions.md`.                              |
| OpenAI Codex                                                                        | Yes.                                                                                   |

- **Claude Code.** A `CLAUDE.md` file imports another file with a line
  `@path`. By default, Claude Code reads `AGENTS.md` only when no
  `CLAUDE.md`, `.claude/CLAUDE.md`, or `CLAUDE.local.md` is in the working
  folder or above it. A developer who adds a personal `CLAUDE.local.md`
  therefore turns `AGENTS.md` off for their own sessions, and earlier
  versions do not read it at all. A `CLAUDE.md` with the import avoids both.
  Claude Code does not read an imported `AGENTS.md` a second time. It
  removes HTML comments from `CLAUDE.md` before it reads the file, so the
  marker lines cost no context. See
  [How Claude remembers your project](https://code.claude.com/docs/en/memory).
- **GitHub Copilot.** `.github/copilot-instructions.md` has no import. The
  pointer is a sentence, so it helps only where Copilot can open a file of
  the repository. Where Copilot reads both files, the pointer adds two
  sentences and repeats no rule. GitHub also lists `CLAUDE.md` among the
  agent instruction files of the Copilot cloud agent, Copilot CLI, and
  Copilot code review on GitHub.com, next to `AGENTS.md`. The page names no
  import syntax, so expect these three to read the line `@AGENTS.md` as
  plain text (checked on 27 December 2026). See
  [Support for different types of custom instructions](https://docs.github.com/en/copilot/reference/custom-instructions-support).
- **OpenAI Codex.** Codex reads `AGENTS.md` from the root of the project
  down to the working folder. See
  [Custom instructions with AGENTS.md](https://developers.openai.com/codex/guides/agents-md).

Turn a file off when your team does not need it, for example
`-p copilotPointer=false`. The pack adds no file for other tools.

## Known limits

- **Title and install order.** Luna adds a section at the end of a file. A
  title that you pass is the first line only when the pack creates
  `AGENTS.md`, or when the file is empty. When the file has content, for
  example the section of another pack, pass no title and write it yourself.
  A title that you pass for a file that has one gives the file two, and
  markdownlint reports MD025.
- **Line endings.** A file with CRLF line endings has LF line endings after
  the install.
- **An import that is already there.** The pack adds `@AGENTS.md` to a
  `CLAUDE.md` that already has the line. Install with
  `-p claudeImport=false` in that case.
- **`rootTasks` and the README.** `repository-tasks` adds its section to
  `README.md`. In a repository without a README, install the pack that
  writes the README title first, for example
  [`foundation-repository`](foundation-repository.md), or the Tasks section
  ends up above the title.
- **No blank line before the section.** Luna adds the section directly below
  the last line of an existing file. markdownlint and Prettier accept that.
- **A pointer is not an import.** A Copilot feature that cannot open files
  gets the two sentences and not the rules.
- **Spelling.** The rules use American English, so that the spelling check
  of [`docs-cspell`](docs-cspell.md) passes with its default language.

## What uninstall leaves

`luna uninstall agent-instructions` removes the three sections and keeps the
rest of each file. A file that had only the section stays, and is empty.
Delete an empty `CLAUDE.md`. The Claude Code documentation says that a
`CLAUDE.md` in the working folder or above it counts, and that Claude Code
then reads the `CLAUDE.md` files and not `AGENTS.md`. It does not say what
happens when the file is empty (checked on 27 December 2026). Without the
file, the question does not come up.

You are meant to add your rules to `AGENTS.md`, so expect uninstall to stop
with `Managed target 'AGENTS.md' has changed`. Luna then changes no file. To
uninstall anyway, save your rules elsewhere, restore the file as it was
after the install, for example from Git history, uninstall, and put your
rules back.

With `rootTasks=true`, uninstall also removes the task scripts and the Tasks
section of `README.md`, unless another installed pack depends on
`repository-tasks`.
