# docs-cspell

Checks the spelling of Markdown files with [cspell](https://cspell.org/). The
pack adds the configuration, a dictionary for the words of your project, and a
step of the `lint` task.

```powershell
luna install docs-cspell@1.0.0
```

The pack needs Node.js 22.18.0 or later, which is what `cspell` 10.7.0 states
in its `engines` field, and PowerShell 7 or later. After the install, run the
install command of your Node package manager, such as `npm install`, and then
`./lint.ps1`. The step starts cspell from `node_modules/`. A package manager
that installs no `node_modules` folder, such as Yarn with Plug'n'Play, is not
supported.

## What it installs

| Pack or file                              | Adds                                                     |
| ----------------------------------------- | -------------------------------------------------------- |
| [`repository-tasks`](repository-tasks.md) | The root task scripts.                                   |
| Keys in `cspell.json`                     | The project dictionary, ignored paths, and words.        |
| `cspell-dictionary.txt`                   | The project dictionary. It has comments and no word yet. |
| `eng/tasks/lint.d/50-cspell.ps1`          | The lint step.                                           |
| Keys in `package.json`                    | `cspell` at 10.7.0 as a development dependency.          |

cspell names each word that it does not know. Correct a word that is wrong.
Add a word that is right, such as a product name, on its own line to
`cspell-dictionary.txt`.

### Which files the step checks

The step checks files whose name ends in `.md` in lower case, in every folder,
also in one whose name starts with a dot. A file in a `node_modules` folder is never selected.

| Scope              | Files                                                                  |
| ------------------ | ---------------------------------------------------------------------- |
| `all`, the default | Markdown files that Git tracks, and new ones that Git does not ignore. |
| `-Scope staged`    | Markdown files that are staged for the next commit.                    |
| `-Scope changed`   | Markdown files that differ from the base branch, and new ones.         |

The steps of [`docs-markdown-tasks`](docs-markdown-tasks.md) and
[`docs-link-check`](docs-link-check.md) select the same files. In a folder
that is not a Git repository, the `all` scope takes every Markdown file below
the root.

To leave a file out of the spelling check only, add its path to `ignorePaths`
in `cspell.json`. Editor extensions for cspell read the same `cspell.json`.
They choose the files to check on their own, so an editor can also mark words
in files that the step does not check.

The step fails with one line that names the missing package when cspell is
not installed.

## Parameters

| Parameter             | Type                | Required | Default | Values |
| --------------------- | ------------------- | -------- | ------- | ------ |
| `additionalLanguages` | enum, more than one | No       | None    | `de`   |

The pack always checks English. `additionalLanguages` names the languages that
cspell checks in addition:

```powershell
luna install docs-cspell@1.0.0 -p additionalLanguages=de
```

| Selection | `language` in `cspell.json`    | Added for German                 |
| --------- | ------------------------------ | -------------------------------- |
| None      | Not written. cspell uses `en`. | Nothing                          |
| `de`      | `en,de`                        | The package and the import below |

German needs a dictionary that cspell does not include. With `de`, the pack
adds the development dependency `@cspell/dict-de-de` at 4.1.5 to
`package.json` and the entry `@cspell/dict-de-de/cspell-ext.json` to `import`
in `cspell.json`. That package has the license LGPL-3.0. Your package manager
downloads it; the pack does not contain it.

English stays selected, because the files that maintained packs install are
written in English.

To change the languages after the install, edit `cspell.json` and
`package.json` by hand as described above, and run the install command of
your package manager. Luna does not apply a new parameter value to an
installed pack.

## How it shares files

`cspell.json` and `package.json` receive their keys with the `json` merge
method. `cspell.json` is a shared file: another pack that installs text with
special terms merges them into `words`, and a pack that adds generated files
merges their paths into `ignorePaths`. Luna adds values to these lists and
keeps the values that are there. The pack itself puts three names into
`words` that files of other maintained packs contain. See [Share files between packs](../../explanation/shared-files.md).

An existing `cspell.json` keeps its content. The pack writes these keys:

| Key                     | In an existing file                                         |
| ----------------------- | ----------------------------------------------------------- |
| `dictionaryDefinitions` | The entry `project-words` is added to the list.             |
| `dictionaries`          | `project-words` is added to the list.                       |
| `ignorePaths`           | `node_modules` and three lock files are added to the list.  |
| `words`                 | Three names are added to the list.                          |
| `import`                | Only with `de`: the German dictionary is added to the list. |
| `language`              | Only with `de`: the value is **replaced** by `en,de`.       |

Without `additionalLanguages`, the pack does not write `language`, so a value
such as `en-GB` stays. With `de`, add your own value to `language` again after
the install, for example `en-GB,de`. The pack writes neither `version` nor
`useGitignore`. The step takes its file list from Git and passes it to cspell,
so the value of `useGitignore` does not change which files the step checks.

`cspell-dictionary.txt` is yours. The pack copies it with `skip-if-exists`,
so an existing file stays unchanged and is not managed. Packs never write
words into it.

The step is a fragment of the `lint` task, which
[`repository-tasks`](repository-tasks.md) owns.

## What uninstall leaves

`luna uninstall docs-cspell` deletes the lint step, and the root task scripts
when no other installed pack needs them. It leaves `cspell.json` and
`package.json` with the merged keys.

It deletes `cspell-dictionary.txt` only while the file still has the content
that Luna wrote. Once you added a word, uninstall stops with `Managed target '<path>' has changed` and
changes nothing. To uninstall anyway, save your words elsewhere, restore the file
to its content right after the install, for example from Git history,
uninstall, and put your words back.
