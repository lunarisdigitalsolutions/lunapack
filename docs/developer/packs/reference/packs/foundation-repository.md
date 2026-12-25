# foundation-repository

Sets up what any repository needs, whatever its technology: line endings,
ignore rules, editor settings, a README, task scripts, commit rules, and Git
hooks.

```powershell
luna install foundation-repository@1.0.0
```

The hooks and the commit rules use Node.js packages, so the repository gets a
`package.json`. After the install, run the install command of your Node
package manager, such as `npm install`. It installs the packages and enables
the hooks in the clone. Every developer runs it once after cloning.

To check the result, make a commit. Git accepts a message such as
`feat: Add the repository foundation` and rejects a message such as
`added stuff`.

## Tiers

The `tier` parameter selects how much the pack installs. Each tier includes
the tiers before it.

| Tier           | Install it                                | Adds                                                           |
| -------------- | ----------------------------------------- | -------------------------------------------------------------- |
| `foundational` | Before the first feature is built         | Everything in the table below except `repository-blame-ignore` |
| `core`         | Before the first production release       | `repository-blame-ignore`                                      |
| `advanced`     | Later, when scale or maturity asks for it | Nothing yet. `advanced` installs the same as `core`.           |

```powershell
luna install foundation-repository@1.0.0 -p tier=core
```

## What it installs

| Pack                                                      | Tier           | Adds                                                          |
| --------------------------------------------------------- | -------------- | ------------------------------------------------------------- |
| [`repository-gitattributes`](repository-gitattributes.md) | `foundational` | Line-ending rules and binary markers in `.gitattributes`      |
| `repository-gitignore`                                    | `foundational` | Operating-system and editor ignores in `.gitignore`           |
| `repository-editorconfig`                                 | `foundational` | General editor settings in `.editorconfig`                    |
| [`repository-readme`](repository-readme.md)               | `foundational` | A README skeleton with purpose, build, run, and test          |
| [`repository-tasks`](repository-tasks.md)                 | `foundational` | Root scripts for init, format, lint, test, start, and clean   |
| [`husky-commitlint`](husky-commitlint.md)                 | `foundational` | Commitlint rules, a guide, and a hook that checks each commit |
| `husky-lint-staged`                                       | `foundational` | Husky with a pre-commit hook that runs lint-staged            |
| [`repository-blame-ignore`](repository-blame-ignore.md)   | `core`         | A `.git-blame-ignore-revs` file                               |

The pack also adds two things of its own:

- A section in `.gitignore` that ignores `node_modules/`, between the lines
  `# BEGIN Lunapack Node.js package ignores` and
  `# END Lunapack Node.js package ignores`.
- One `lint-staged` entry in `package.json`:
  `"lint-staged.placeholder": "node --version"`. lint-staged stops every
  commit when it has no task at all. The entry is for a file named
  `lint-staged.placeholder`, which no repository has, so it never runs. It
  starts no tool on your files. Packs that format or check staged files merge
  their tasks next to it, and you can add your own. You may delete the entry
  once `lint-staged` has another one.

`repository-commitlint`, which `husky-commitlint` installs, has a post-install
script that installs Commitlint with npm. Luna asks before it runs the script.
Pass `--scripts skip` to install the files only; `npm install` then installs
Commitlint from `package.json`.

## Parameters

| Parameter | Type | Required | Default        | Values                             |
| --------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`    | enum | No       | `foundational` | `foundational`, `core`, `advanced` |

This is the only parameter that the pack declares. The packs it installs keep
their own optional parameters, which you pass in the same command:
`projectName` sets the README title, `scopes` sets the allowed commit scopes,
and `prepareCommand` sets the command of the `prepare` script.

```powershell
luna install foundation-repository@1.0.0 -p projectName="Order service" -p scopes=api -p scopes=docs
```

### The README title

Without `projectName`, the README section starts with the Purpose heading and
has no title. This keeps a second title out of a `README.md` that already has
one. In a new repository, pass `projectName` as shown above, or add a
first-level heading at the top of `README.md` yourself.

Leave `projectName` out when
[`foundation-documentation`](foundation-documentation.md) is already
installed. It installs the same README pack, and Luna stops an install that
names the project a second time. See
[Install with foundation-repository](foundation-documentation.md#install-with-foundation-repository).

## How it shares files

Every file that several packs write is merged, not replaced. `.gitattributes`,
`.gitignore`, `.editorconfig`, `README.md`, `.husky/pre-commit`, and
`.husky/commit-msg` receive marked sections, and `package.json` receives JSON
keys. Existing content of these files stays. See
[Share files between packs](../../explanation/shared-files.md).

The install stops without changing anything when the repository already has a
`.commitlintrc.cjs`, a `docs/developer/conventional-commits.md`, a hook script
in `.husky/pre-commit.d/` or `.husky/commit-msg.d/` with the same name, or one
of the root task scripts, with other content.

## Move to a higher tier

Luna does not apply a new `tier` value to an installed pack. A second install
with another tier stops and changes nothing:

```text
error: Parameter 'tier' is not declared by the resolved pack graph.
```

Without the parameter, the message is
`error: Pack 'foundation-repository' is already installed.`, and
`luna update foundation-repository --parameter tier=core` reports
`foundation-repository 1.0.0 is current.` To move up, install the pack that
the tier adds:

```powershell
luna install repository-blame-ignore@1.0.0
```

## What uninstall leaves

`luna uninstall foundation-repository` removes the marked sections and the
copied files of every pack it installed. It leaves:

- `package.json` with the keys that the packs merged into it;
- files that only had a marked section, as empty files;
- `node_modules/` and the lock file of your package manager;
- everything that was in the repository before the install.

Uninstall stops and changes nothing when you edited any file that Luna copied
or added a marked section to, after the install. Luna names the first such
file:

```text
error: Managed target '.gitignore' has changed.
```

This holds for every file with a marked section: `README.md`, `.gitignore`,
`.gitattributes`, `.editorconfig`, `.husky/pre-commit`, and
`.husky/commit-msg`. A line that you add outside the section is an edit too,
and you are meant to edit most of these files. Changes to `package.json` do
not stop uninstall.

To uninstall anyway:

1. Commit or save your current files.
2. Restore each file that Luna names to its content right after the install,
   for example with `git restore --source <commit> -- <path>` from the commit
   that added the foundation.
3. Run `luna uninstall foundation-repository` again. Repeat step 2 when Luna
   names another file.
4. Put your own content back into the files.
