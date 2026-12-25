# husky-commitlint

Checks the message of every commit with Commitlint, from a Husky `commit-msg`
hook. Git rejects a commit whose message breaks the rules in
`.commitlintrc.cjs`.

```powershell
luna install husky-commitlint@1.0.0
```

The pack needs Node.js and a Node package manager. After the install, run the
install command of your package manager, such as `npm install`. It installs
the packages and enables the hooks in the clone. Every developer runs it once
after cloning.

## What it installs

| Pack or file                           | Adds                                                              |
| -------------------------------------- | ----------------------------------------------------------------- |
| `husky`                                | Husky and the `prepare` script that enables the hooks.            |
| `repository-commitlint`                | `.commitlintrc.cjs` with the rules, and a guide to the format.    |
| A section in `.husky/commit-msg`       | A loader that runs every script in `.husky/commit-msg.d/`.        |
| `.husky/commit-msg.d/50-commitlint.sh` | The script that runs Commitlint on the commit message.            |
| Keys in `package.json`                 | `@commitlint/cli` and `@commitlint/config-conventional` at 21.3.0 |

`repository-commitlint` has a post-install script that installs the same two
packages with npm. Luna asks before it runs the script. The keys in
`package.json` make the hook work when you skip the script: the install
command of your package manager then installs Commitlint.

A message passes when it has the form `type(scope): Subject`, such as
`feat: Add the order export`. The guide that `repository-commitlint` installs,
`docs/developer/conventional-commits.md`, lists the types. That guide still
says that only pull request titles are checked. With this pack, every commit
message is checked too.

## Parameters

None of its own. `repository-commitlint` has the optional `scopes` parameter
for the allowed scopes, and `husky` has `prepareCommand`. Pass them in the
same command:

```powershell
luna install husky-commitlint@1.0.0 -p scopes=api -p scopes=docs
```

## How it shares files

The pack owns the `commit-msg` hook in the same way that `husky` owns the
`pre-commit` hook. It adds a loader to `.husky/commit-msg` with the `section`
merge method, between the lines `# BEGIN Lunapack commit-msg fragments` and
`# END Lunapack commit-msg fragments`. An existing hook keeps its content.

The loader runs every `*.sh` file in `.husky/commit-msg.d/` in file name
order. Each script gets the path of the commit message file as its first
argument, and the commit stops at the first script that fails. To add another
check, add a script to that folder. A pack that does so depends on
`husky-commitlint`. See
[Share files between packs](../../explanation/shared-files.md).

`package.json` receives its keys with the `json` merge method.

## What uninstall leaves

`luna uninstall husky-commitlint` removes the loader section, the Commitlint
script, and the files of `husky` and `repository-commitlint` when no other
installed pack needs them. It leaves `package.json` with the merged keys, and
hook files that only had a marked section as empty files.

Uninstall stops with `Managed target '<path>' has changed` when you edited
`.husky/commit-msg`, `.husky/pre-commit`, or a copied file after the install.
Lines that you added outside the marked section count as an edit. Restore the
file as it was after the install, for example from Git history, uninstall, and
add your lines again.
