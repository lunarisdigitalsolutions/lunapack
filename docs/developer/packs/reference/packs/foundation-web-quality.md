# foundation-web-quality

Sets up the quality checks of a web project: an npm policy, linters for
TypeScript or JavaScript, styles, and HTML, a few static accessibility rules,
and the same checks before every commit.

```powershell
luna install foundation-web-quality@1.0.0
```

For a project without TypeScript:

```powershell
luna install foundation-web-quality@1.0.0 -p language=javascript
```

After the install, run `npm install` once in every clone. It also enables the
Git hooks. Then run the tasks from the repository root:

```powershell
./format.ps1
./lint.ps1
```

A repository without a `package.json` gets one. The pack ships configuration
and scripts for development only, and no code that runs in your application.

## Requirements

| Requirement | Version                               | Needed by                         |
| ----------- | ------------------------------------- | --------------------------------- |
| Node.js     | 22.22.2, 24.15.0, or 26.0.0 and later | Stylelint and html-validate       |
| npm         | 11.16.0 or later                      | The install script review         |
| PowerShell  | 7 or later                            | The root task scripts             |
| Git         | Any                                   | The hooks and the scopes of tasks |

The pack is for npm. pnpm and Yarn do not read every setting in `.npmrc`, and
they can refuse to run when `packageManager` names npm.

## What it installs

| Pack                                                  | Language     | Adds                                                            |
| ----------------------------------------------------- | ------------ | --------------------------------------------------------------- |
| [`web-npm-policy`](web-npm-policy.md)                 | Both         | `.nvmrc`, npm settings, and the checks of installed packages    |
| [`web-typescript-config`](web-typescript-config.md)   | `typescript` | Strict compiler options and a type check                        |
| [`web-eslint-config`](web-eslint-config.md)           | Both         | ESLint rules for the language, with a lint and a format step    |
| [`web-stylelint-config`](web-stylelint-config.md)     | Both         | Stylelint rules for CSS and SCSS, with a lint and a format step |
| [`web-html-lint`](web-html-lint.md)                   | Both         | html-validate for HTML files, with a lint and a format step     |
| [`web-accessibility-lint`](web-accessibility-lint.md) | Both         | Accessibility rules for HTML files, in the same step            |
| `husky-lint-staged`                                   | Both         | Husky and a pre-commit hook that runs lint-staged               |
| `lint-staged-javascript`, `lint-staged-typescript`    | By language  | ESLint and Prettier for staged files                            |
| `lint-staged-stylelint`                               | Both         | Stylelint and Prettier for staged CSS and SCSS files            |
| `lint-staged-html`                                    | Both         | Prettier for staged HTML files                                  |
| `lint-staged-cspell`                                  | Both         | A spelling check for staged Markdown files                      |

These packs bring [`repository-tasks`](repository-tasks.md),
`repository-prettier-config`, [`docs-cspell`](docs-cspell.md), and
[`security-dependency-scan`](security-dependency-scan.md). The pack itself
adds a marked section to `.gitignore` that ignores `node_modules/`.

### Checks from the root tasks

| Step                | Checks                                                                 |
| ------------------- | ---------------------------------------------------------------------- |
| `20-typescript.ps1` | The types of the whole project. Only with `language=typescript`.       |
| `25-eslint.ps1`     | ESLint and Prettier for JavaScript and TypeScript. A warning fails it. |
| `30-stylelint.ps1`  | Stylelint and Prettier for CSS and SCSS. A warning fails it.           |
| `35-html.ps1`       | html-validate and Prettier for HTML. A warning fails it.               |
| `50-cspell.ps1`     | The spelling of Markdown files.                                        |

Steps 25, 30, and 35 also exist for `format.ps1`, which corrects what the
tools can correct. Each step reads the files that Git tracks and new files
that Git does not ignore. `-Scope staged` and `-Scope changed` select fewer
files.

### Checks before a commit

The hook runs ESLint, Stylelint, Prettier, and cspell on the staged files. It
does not check types or HTML rules. Run `./lint.ps1` in your pipeline, because
a developer can skip a hook.

## Parameters

| Parameter  | Type | Required | Default        | Values                             |
| ---------- | ---- | -------- | -------------- | ---------------------------------- |
| `tier`     | enum | No       | `foundational` | `foundational`, `core`, `advanced` |
| `language` | enum | No       | `typescript`   | `typescript`, `javascript`         |

**Every tier installs the same in version 1.0.0.** All parts are meant to be
in place before the first feature. The parameter exists so that the command
is the same for every foundation.

With `language=javascript`, the pack installs no TypeScript package and no
`tsconfig` file. To add TypeScript later, uninstall the pack and install it
with the other value. Luna does not apply a new value to an installed pack.

## Install next to other packs

The pack installs after [`starter-repository`](starter-repository.md) and next
to the other foundations. Shared parts are installed once:

```powershell
luna install starter-repository@1.0.0 -p projectName="My project"
luna install foundation-web-quality@1.0.0
```

## In a repository that already has files

- `tsconfig.json`, `eslint.config.mjs`, `stylelint.config.mjs`, and `.nvmrc`
  stay as they are. The shared rules then apply only after you extend
  `./tsconfig.base.json` and import `./eslint.base.mjs`.
- `package.json` and `.htmlvalidate.json` receive JSON keys. **A value that
  both have gets the value of the pack**, such as the version of `eslint` or
  `typescript`, `engines.node`, and `packageManager`. Review the change to
  `package.json` before you commit.
- `.npmrc`, `.gitignore`, and `.prettierignore` receive a marked section at
  the end.
- The install stops and changes nothing when another file that it copies
  exists with other content, such as `prettier.config.cjs` or `lint.ps1`.

## Limits

- The accessibility rules read plain HTML files. They do not cover JSX or
  framework templates, and nothing is tested in a browser. A run without a
  finding does not mean that a page is accessible or meets a standard.
- ESLint has no rules for a framework. Add its plugin to `eslint.config.mjs`.
- The pack adds no pipeline. See
  [`github-dependency-scan-workflow`](github-dependency-scan-workflow.md) for
  the dependency scan on GitHub.

## What uninstall leaves

`luna uninstall foundation-web-quality` removes the marked sections and the
copied files. It leaves the keys in `package.json`, `.htmlvalidate.json`, and
`cspell.json`, and files that only had a marked section, as empty files. Files
that existed before the install stay.

Uninstall stops and changes nothing when you edited a file that Luna created,
which is normal for `eslint.config.mjs`. Save your version, restore the file
to its content right after the install, uninstall, and put your version back.

### Clean up `package.json` so that commits keep working

Luna does not remove merged JSON values. When the pre-commit hook stays, for
example because `starter-repository` is installed, `lint-staged` still runs
ESLint and Stylelint, whose configuration files are gone. **A commit with a
JavaScript, TypeScript, CSS, or SCSS file then fails**, for example with
"ESLint couldn't find an eslint.config.* file".

Remove these entries from `lint-staged` in `package.json`:

- `*.{js,mjs,cjs,jsx}`
- `*.{ts,tsx,mts,cts}` (only with `language=typescript`)
- `*.css`
- `*.scss`

If a CSS or SCSS entry ran Prettier before the install, set it back to
`prettier --write` instead. The `*.html` entry runs only Prettier. The
`*.md` entry runs cspell, which keeps working while
[`docs-cspell`](docs-cspell.md) is installed. Remove it if you no longer use
cspell.

Then remove these from `devDependencies`, unless you use them yourself, and
run `npm install`:

- `eslint`, `@eslint/js`,
  `@eslint-community/eslint-plugin-eslint-comments`, and `globals`
- `typescript` and `typescript-eslint` (only with `language=typescript`)
- `stylelint`, `stylelint-config-standard`, and
  `stylelint-config-standard-scss`
- `html-validate`

To keep a tool, keep its entry and its packages, and keep a configuration file
of your own for it that does not import `eslint.base.mjs`.
