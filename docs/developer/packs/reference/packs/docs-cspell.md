# docs-cspell

Checks the spelling of Markdown files with [cspell](https://cspell.org/). The
pack adds the configuration, a dictionary for the words of your project, and a
step of the `lint` task.

```powershell
luna install docs-cspell@1.0.0
```

The pack needs Node.js and PowerShell 7 or later. After the install, run the
install command of your Node package manager, such as `npm install`, and then
`./lint.ps1`.

## What it installs

| Pack or file                              | Adds                                                            |
| ----------------------------------------- | --------------------------------------------------------------- |
| [`repository-tasks`](repository-tasks.md) | The root task scripts.                                          |
| Keys in `cspell.json`                     | The language, the project dictionary, ignored paths, and words. |
| `cspell-dictionary.txt`                   | The project dictionary. It has comments and no word yet.        |
| `eng/tasks/lint.d/50-cspell.ps1`          | The lint step.                                                  |
| Keys in `package.json`                    | `cspell` at 10.7.0 as a development dependency.                 |

cspell names each word that it does not know. Correct a word that is wrong.
Add a word that is right, such as a product name, on its own line to
`cspell-dictionary.txt`.

The step checks files that end in `.md`. With `-Scope staged` or
`-Scope changed`, it checks only the Markdown files in that scope. cspell
skips files that `.gitignore` ignores and the paths under `ignorePaths` in
`cspell.json`. Editor extensions for cspell read the same `cspell.json`.

The step fails with one line that names the missing package when cspell is
not installed.

## Parameters

| Parameter  | Type                | Required | Default | Values     |
| ---------- | ------------------- | -------- | ------- | ---------- |
| `language` | enum, more than one | No       | `en`    | `en`, `de` |

Repeat the parameter to check more than one language:

```powershell
luna install docs-cspell@1.0.0 -p language=en -p language=de
```

| Selection     | `language` in `cspell.json` | Added for German                 |
| ------------- | --------------------------- | -------------------------------- |
| `en`          | `en`                        | Nothing                          |
| `de`          | `de`                        | The package and the import below |
| `en` and `de` | `en,de`                     | The package and the import below |

German needs a dictionary that cspell does not include. With `de`, the pack
adds the development dependency `@cspell/dict-de-de` at 4.1.5 to
`package.json` and the entry `@cspell/dict-de-de/cspell-ext.json` to `import`
in `cspell.json`. That package has the license LGPL-3.0. Your package manager
downloads it; the pack does not contain it.

To change the language after the install, edit `cspell.json` and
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

An existing `cspell.json` keeps its other content. Two keys are replaced when
they have another value: `version` becomes `0.2`, and `language` becomes the
selected languages.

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
