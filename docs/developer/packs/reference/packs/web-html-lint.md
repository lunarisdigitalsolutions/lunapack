# web-html-lint

Checks HTML files with [html-validate](https://html-validate.org/) and formats
them with Prettier, from the root `lint` and `format` tasks.

```powershell
luna install web-html-lint@1.0.0
```

Run `npm install`, then `./format.ps1` and `./lint.ps1`. The steps need
PowerShell 7. html-validate runs offline.

## What it installs

| File                                  | Content                                        |
| ------------------------------------- | ---------------------------------------------- |
| Keys in `.htmlvalidate.json`          | `root` and the preset `html-validate:standard` |
| `35-html.ps1` in `lint.d`, `format.d` | The steps in `eng/tasks/`                      |
| A key in `package.json`               | `html-validate` at 11.30.0                     |

The pack also installs `repository-prettier-config` and
[`repository-tasks`](repository-tasks.md).

The preset has the rules that follow the HTML standard, such as elements that
are not closed, an `id` that occurs twice, and content that an element does
not allow. It has no rules about style, so it does not contradict Prettier.
Install [`web-accessibility-lint`](web-accessibility-lint.md) to add
accessibility rules.

## Framework templates

The steps read every `*.html` file. html-validate does not know the syntax of
a framework, such as Angular bindings. Exclude such templates, and check them
with the linter of the framework:

```text
# .htmlvalidateignore
*.component.html
```

Prettier still formats them. To exclude a file there as well, add it to
`.prettierignore`.

## In a repository that already has files

An existing `.htmlvalidate.json` keeps its rules. The preset is added to
`extends`, and `root` becomes `true`.

## What uninstall leaves

The keys in `.htmlvalidate.json` and `package.json`.
