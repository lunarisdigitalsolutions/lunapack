# Share files between packs

Some files are written by several packs: `.gitignore`, `package.json`,
`.husky/pre-commit`, and others. Use one pattern for all of them, so that packs
combine in any order, keep existing content, and uninstall cleanly.

## The pattern

1. **One core pack owns the entry file.** The entry file is the file that the
   tool reads, such as `.husky/pre-commit`. Only the core pack decides how that
   file is created.
2. **Every other pack adds a contribution.** Choose the first way that the file
   type supports:
   - **Named merge strategy.** The pack merges its own part into the entry
     file with `merge:section`, `merge:json`, or `merge:lines`. Use this where
     Luna has a merge method for the file type.
   - **Fragment that the core loads.** The pack copies its own file into a
     fragment folder, and the entry file of the core pack loads every file in
     that folder. Use this where Luna has no merge method for the file type, or
     where the order of the parts matters to the tool.
3. **No pack copies a file that another pack may also write.** A copy target
   stops the install when the file already exists, and Luna allows only merge
   strategies to share a target.

A contributing pack depends on the core pack when the entry file must exist for
the contribution to work.

## Which way applies to which file

| File                              | Core pack                               | Way                                              |
| --------------------------------- | --------------------------------------- | ------------------------------------------------ |
| `.gitignore`                      | None needed                             | `merge:section`                                  |
| `.gitattributes`                  | None needed                             | `merge:section`                                  |
| `.editorconfig`                   | None needed                             | `merge:section`                                  |
| `package.json`                    | None needed                             | `merge:json`                                     |
| `AGENTS.md`                       | None needed                             | `merge:section`                                  |
| `README.md`                       | None needed                             | `merge:section`                                  |
| `.husky/pre-commit`               | `husky`                                 | Fragments in `.husky/pre-commit.d/`              |
| `.husky/commit-msg`               | `husky-commitlint`                      | Fragments in `.husky/commit-msg.d/`              |
| `Directory.Build.props`           | The pack that sets up the build         | Fragments in `eng/build/`, loaded by `Import`    |
| `Directory.Packages.props`        | The pack that sets up central packaging | Fragments in `eng/packages/`, loaded by `Import` |
| Root task scripts                 | `repository-tasks`                      | Fragments in `eng/tasks/<task>.d/`               |
| `cspell.json`                     | None needed                             | `merge:json`                                     |
| `.remarkrc.json`                  | None needed                             | `merge:json`                                     |
| `.npmrc`, `.prettierignore`       | None needed                             | `merge:section`                                  |
| `.htmlvalidate.json`              | None needed                             | `merge:json`                                     |
| `index.md` below `docs/`          | None needed                             | `merge:section`                                  |
| `SECURITY.md`                     | None needed                             | `merge:section`                                  |
| `.github/CODEOWNERS`              | None needed                             | `merge:section`                                  |
| `CLAUDE.md`                       | None needed                             | `merge:section`                                  |
| `.github/copilot-instructions.md` | None needed                             | `merge:section`                                  |
| `.mcp.json`, `.vscode/mcp.json`   | None needed                             | `merge:json`                                     |

Prefer `merge:section` over `merge:lines` for text files. Luna removes a marker
section on uninstall, but it leaves merged lines and merged JSON values in the
file. See [Ownership and safety](ownership-and-safety.md).

## Examples

### `.gitignore`, `.gitattributes`, `.editorconfig`, `AGENTS.md`, `README.md`: marker section

Each pack adds one section with its own markers. The first and the last line of
the source file are the markers, written as a comment of the file type.

```yaml
managedFiles:
  - source: fragments/.gitignore/dotnet-gitignore.gitignore
    target: .gitignore
    strategy:
      type: merge
      method: section
```

```gitignore
# BEGIN Lunapack .NET ignores
**/bin/
**/obj/
# END Lunapack .NET ignores
```

Use the same form for Markdown files, with HTML comments as markers:

```markdown
<!-- BEGIN Lunapack build commands -->

Run `dotnet build` before you open a pull request.

<!-- END Lunapack build commands -->
```

Keep the merge input in `fragments/<target>/`, with one exception: the input
for `.gitattributes` lives in `fragments/gitattributes/`, without the leading
dot, because Git hosts reject a push that contains a directory named
`.gitattributes`.

Keep the markers unchanged in later versions. Changed markers give consumers a
second section. In `.editorconfig`, each pack adds a section for its own file
globs. Later sections win for the same glob, so a pack for one language depends
on the general pack that it refines.

### `index.md` below `docs/`: one section for each pack

A folder of documentation has an `index.md` that lists its pages. A pack that
adds pages to the folder adds a section with links to them, and does not copy
the index. `docs-structure` adds the title and the purpose of each folder, and
`docs-arc42` adds the list of its pages to `docs/architecture/index.md`:

```yaml
managedFiles:
  - source: fragments/docs/architecture/index.md/docs-arc42.md
    target: docs/architecture/index.md
    strategy:
      type: merge
      method: section
```

Sections appear in the order in which the packs are installed. A pack whose
section needs the title above it depends on `docs-structure`. A section that
links the pages of two packs belongs to a pack that depends on both, so that a
link never points to a page that is not installed. `foundation-documentation`
adds the link from `docs/index.md` to the decision records for that reason. Pages that people
fill in, such as a glossary, are not shared: the pack that owns one copies it
with `skip-if-exists`.

### `SECURITY.md`: one section for each pack

`security-disclosure` adds its security policy to `SECURITY.md` as a marked
section, so an existing file keeps its content. The section brings a title
that a parameter turns off, as the README section of `repository-readme`
does, because a file that already has a title must not get a second one.
`github-community-health@1.0.0` does not follow this pattern yet: it copies
the whole file. The page of
[`security-disclosure`](../reference/packs/security-disclosure.md#with-github-community-health)
says how the two packs install together. Files that a project maintains after
the install, such as `.gitleaks.toml` or a licence policy, are not shared:
the pack that owns one copies it with `skip-if-exists`.

### Agent files: rules in one file, pointers in the others

`agent-instructions` adds general rules to `AGENTS.md` as a marked section.
A pack with rules for one technology adds its own section to `AGENTS.md`,
and never to `CLAUDE.md` or `.github/copilot-instructions.md`: those two
files hold only the import and the pointer to `AGENTS.md`. The section of
`agent-instructions` brings the title of the file when it gets the
parameter `title`, so a pack that needs the title above its section is
installed after it. No other pack adds a title to `AGENTS.md`.

`agent-mcp-config` merges the key with the server list into `.mcp.json` and
`.vscode/mcp.json`. A pack that adds a server merges one entry under that
key, with an exact version and without a secret. The page of
[`agent-mcp-config`](../reference/packs/agent-mcp-config.md) has the two
formats.

### `cspell.json` and `.remarkrc.json`: lists that grow

Both files use the JSON merge described below. A pack that installs text with
special terms merges them into `words` in `cspell.json`, and a pack that adds
generated files merges their paths into `ignorePaths`. Luna adds a value to a
list only when the list does not have it yet. A single value is different: the
merge replaces the value that is there. A pack therefore merges a single value,
such as `language` in `cspell.json`, only when the consumer selected it with a
parameter, and its page says so. The project dictionary
`cspell-dictionary.txt` belongs to the consumer, and no pack writes to it.

### `package.json`: JSON merge

Each pack merges only its own keys. Objects merge recursively, so several packs
can add entries under the same key.

```yaml
managedFiles:
  - source: fragments/package.json/lint-staged-css.json
    target: package.json
    strategy:
      type: merge
      method: json
```

```json
{
  "lint-staged": {
    "*.css": "prettier --write"
  }
}
```

Do not set a key that another pack sets to a different value. Use the same form
for other JSON files that tools read, such as `dotnet-tools.json`,
`global.json`, and `.vscode/settings.json`.

### `.husky/pre-commit`: fragments that the hook runs

A shell hook runs its commands in order, and Luna has no merge method that
keeps an order between packs. The core pack owns the hook. It adds a loader to
the hook with `merge:section`, so that a hook that already exists keeps its
content. The loader runs every script in a fragment folder:

```sh
# BEGIN Lunapack pre-commit fragments
for script in .husky/pre-commit.d/*.sh; do
  if [ -f "$script" ]; then
    sh "$script" || exit $?
  fi
done
# END Lunapack pre-commit fragments
```

Another pack adds one script and depends on the core pack. The number in the
file name sets the order:

```yaml
managedFiles:
  - source: targets/.husky/pre-commit.d/50-lint-staged.sh
    target: .husky/pre-commit.d/50-lint-staged.sh
```

`.husky/commit-msg` follows the same form. The `husky-commitlint` pack owns
that hook. Its loader runs every script in `.husky/commit-msg.d/` and passes
the path of the commit message file on to each of them. A pack that adds
another check of the commit message adds one script to that folder and depends
on `husky-commitlint`. See the
[`husky-commitlint` page](../reference/packs/husky-commitlint.md).

### Root task scripts: fragments that the task runs

The root scripts `init.ps1`, `format.ps1`, `lint.ps1`, `test.ps1`, `start.ps1`,
and `clean.ps1` run steps in an order, so they follow the same idea as the
hook. The `repository-tasks` pack owns the root scripts. Each of them runs
every `*.ps1` file in the fragment folder of its task, in file name order.
Another pack adds one step and depends on `repository-tasks`:

```yaml
packs:
  - id: repository-tasks
    version: 1.0.0
managedFiles:
  - source: targets/eng/tasks/lint.d/50-markdown.ps1
    target: eng/tasks/lint.d/50-markdown.ps1
```

See the [`repository-tasks` page](../reference/packs/repository-tasks.md) for what a
step receives and when it fails.

### `Directory.Build.props` and `Directory.Packages.props`: fragments that MSBuild imports

Luna has no merge method that understands XML. `merge:section` appends its
section after the closing `</Project>` tag of a file that already exists, so it
only fits a file that no other pack or person writes. The core pack owns the
entry file, and the entry file imports every fragment:

```xml
<!-- Directory.Build.props, owned by the core pack -->
<Project>
  <Import Project="eng/build/*.props" />
</Project>
```

Another pack adds one fragment file and depends on the core pack:

```yaml
managedFiles:
  - source: targets/eng/build/Analyzers.props
    target: eng/build/Analyzers.props
```

`Directory.Packages.props` works the same way, with fragments under
`eng/packages/` that contain `PackageVersion` items.

## When a repository already has the file

- **Merge strategy:** Luna keeps the existing content and adds the part of the
  pack.
- **Fragments, shell hook:** the core pack adds its loader as a marker section,
  so the existing hook stays.
- **Fragments, MSBuild file:** a marker section does not work, because Luna
  appends it after the closing `</Project>` tag. The core pack copies the entry
  file with `skip-if-exists` and tells the consumer in an instruction which
  `Import` line to add to the existing file.

## See also

- [Merge content into shared files](../how-to/merge-managed-content.md) for the
  merge methods.
- [Composition and lifecycle](composition-and-lifecycle.md) for the order in
  which contributions apply.
