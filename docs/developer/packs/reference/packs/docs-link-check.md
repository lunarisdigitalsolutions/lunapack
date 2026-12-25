# docs-link-check

Checks the links in Markdown files. A link to another file must point to a
file that exists, and a link to a heading must point to a heading that exists,
in the same file or in another one. The check needs no network.

```powershell
luna install docs-link-check@1.0.0
```

The pack needs Node.js and PowerShell 7 or later. After the install, run the
install command of your Node package manager, such as `npm install`, and then
`./lint.ps1`.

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

The step checks files that end in `.md`. With the `all` scope, remark skips
`node_modules`, folders whose name starts with a dot, and the paths in a
`.remarkignore` file. With `-Scope staged` or `-Scope changed`, the step
checks only the links in the Markdown files in that scope. It then does not
notice a link in another file that a renamed or deleted file has broken, so
run the `all` scope in your pipeline.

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

The step is a fragment of the `lint` task, which
[`repository-tasks`](repository-tasks.md) owns.

## What uninstall leaves

`luna uninstall docs-link-check` deletes the lint step, and the root task
scripts when no other installed pack needs them. It leaves `.remarkrc.json`
and `package.json` with the merged keys. Delete `.remarkrc.json` and the
three packages yourself when nothing else uses remark.
