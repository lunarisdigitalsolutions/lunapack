# docs-link-check

Checks the links in Markdown files. A link to another file must point to a
file that exists, and a link to a heading must point to a heading that exists,
in the same file or in another one. The check needs no network.

```powershell
luna install docs-link-check@1.0.0
```

The pack needs Node.js and PowerShell 7 or later. The three packages state no
Node.js version in their `engines` field. After the install, run the install
command of your Node package manager, such as `npm install`, and then
`./lint.ps1`. The step starts remark from `node_modules/`. A package manager
that installs no `node_modules` folder, such as Yarn with Plug'n'Play, is not
supported.

## What it installs

| Pack or file                              | Adds                                                             |
| ----------------------------------------- | ---------------------------------------------------------------- |
| [`repository-tasks`](repository-tasks.md) | The root task scripts.                                           |
| Keys in `.remarkrc.json`                  | The plugin `remark-validate-links`, without a repository lookup. |
| `eng/tasks/lint.d/60-link-check.ps1`      | The lint step.                                                   |
| Keys in `package.json`                    | Three development dependencies, listed below.                    |

| Package                    | Version | Purpose                                       |
| -------------------------- | ------- | --------------------------------------------- |
| `remark-cli`               | 12.0.1  | Runs the plugins on Markdown files.           |
| `remark-validate-links`    | 13.1.0  | Checks links to files and headings.           |
| `remark-lint-no-dead-urls` | 2.0.1   | Checks links to other sites, only on request. |

The check runs with [remark](https://remark.js.org/), which needs only
Node.js. It reads each Markdown file and compares every relative link with
the files and headings that exist. A heading has the anchor that GitHub gives
it. The step reports each broken link with its file and line, and the task
then fails:

```text
docs/links.md
3:9-3:32 warning Cannot find file `missing-page.md` missing-file remark-validate-links:missing-file
```

### Which files the step checks

The step checks files whose name ends in `.md` in lower case, in every folder,
also in one whose name starts with a dot. A file in a `node_modules` folder is never selected.

| Scope              | Files                                                                  |
| ------------------ | ---------------------------------------------------------------------- |
| `all`, the default | Markdown files that Git tracks, and new ones that Git does not ignore. |
| `-Scope staged`    | Markdown files that are staged for the next commit.                    |
| `-Scope changed`   | Markdown files that differ from the base branch, and new ones.         |

The steps of [`docs-markdown-tasks`](docs-markdown-tasks.md) and
[`docs-cspell`](docs-cspell.md) select the same files. In a folder that is not
a Git repository, the `all` scope takes every Markdown file below the root. To leave a file out of the link check only,
add its path to a `.remarkignore` file. remark reads it in every scope.

With `-Scope staged` or `-Scope changed`, the step does not notice a link in
another file that a renamed or deleted file has broken. Run the `all` scope in
your pipeline. A link to a heading in another file is checked in every scope,
because remark reads the file that the link points to.

### Check links to other sites

Links that start with `http://` or `https://` are not checked. Such a check
is slow, and it fails when the other site is down. To check them as well, set
the environment variable `LINK_CHECK_EXTERNAL` to `true` for one run:

```powershell
$env:LINK_CHECK_EXTERNAL = 'true'
./lint.ps1
```

Do that in a scheduled job and not for every pull request. The variable adds
the plugin `remark-lint-no-dead-urls` to that run.

## Parameters

None.

## How it shares files

`.remarkrc.json` and `package.json` receive their keys with the `json` merge
method. An existing `.remarkrc.json` keeps its settings and plugins, and the
plugin of this pack is added to the `plugins` list. Every plugin in that file
runs during the check, so a plugin that reports its own findings can fail the
step. See [Share files between packs](../../explanation/shared-files.md).

The plugin has the option `"repository": false`. Without it, the plugin asks
Git for the address of the remote `origin` and stops in a clone that has
none.

When `plugins` already lists `remark-validate-links`, the file then names the
plugin twice: your entry, and the entry of this pack with its option. remark
runs the plugin once, with the option of the later entry, and reports each
broken link once. Delete one of the two entries when you want the file tidy.

The step is a fragment of the `lint` task, which
[`repository-tasks`](repository-tasks.md) owns.

## Known findings of `npm audit`

On 2026-12-25, `npm audit` reported 9 findings of moderate severity for a
fresh install of this pack. `remark-cli` and `remark-validate-links` bring
`unified-engine`, which uses versions of `glob` and `minimatch` that have
published advisories. npm also prints a deprecation warning for `glob` during
the install. The three pinned versions were the newest releases on that date,
so no update removes the findings. The tools are development tools and are not
part of what you ship. This page does not say that the findings are harmless.
Run `npm audit` to see the current state, and decide whether it is acceptable
for your repository.

## What uninstall leaves

`luna uninstall docs-link-check` deletes the lint step, and the root task
scripts when no other installed pack needs them. It leaves `.remarkrc.json`
and `package.json` with the merged keys. Delete `.remarkrc.json` and the
three packages yourself when nothing else uses remark.
