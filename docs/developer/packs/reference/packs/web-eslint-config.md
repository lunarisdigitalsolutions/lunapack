# web-eslint-config

Lints JavaScript and TypeScript with [ESLint](https://eslint.org/) and formats
them with Prettier, from the root `lint` and `format` tasks.

```powershell
luna install web-eslint-config@1.0.0
luna install web-eslint-config@1.0.0 -p language=javascript
```

Run `npm install`, then `./format.ps1` and `./lint.ps1`. The steps need
PowerShell 7.

## Parameters

| Parameter  | Type | Required | Default      | Values                     |
| ---------- | ---- | -------- | ------------ | -------------------------- |
| `language` | enum | No       | `typescript` | `typescript`, `javascript` |

With `typescript`, the pack also installs
[`web-typescript-config`](web-typescript-config.md) and `typescript-eslint`.
With `javascript`, it installs neither, and no `typescript` package.

## What it installs

| File                                    | Owner       | Content                                                       |
| --------------------------------------- | ----------- | ------------------------------------------------------------- |
| `eslint.base.mjs`                       | The pack    | The shared rules for the language                             |
| `eslint.config.mjs`                     | The project | Imports the shared rules. Add plugins and your own rules here |
| `25-eslint.ps1` in `lint.d`, `format.d` | The pack    | The steps in `eng/tasks/`                                     |
| Keys in `package.json`                  | Shared      | ESLint and its plugins at exact versions                      |
| A section in `.prettierignore`          | Shared      | Script files that other packs install                         |

The pack also installs `repository-prettier-config` and
[`repository-tasks`](repository-tasks.md).

## The rules

- The recommended rules of ESLint, and `eqeqeq`.
- For TypeScript files, `strictTypeChecked` and `stylisticTypeChecked` of
  typescript-eslint. They read the types, so `tsconfig.json` must include every
  TypeScript file.
- Limits: 300 lines for a file, 30 lines for a function, a complexity of 14,
  and a nesting depth of 4. The limit for functions is off in `*.test.*` and
  `*.spec.*` files.
- A comment that turns a rule off must name the rule and give a reason after
  `--`, and must be needed.

`eqeqeq` and the limits are starting values, not requirements. A project may
change or turn off each of them in `eslint.config.mjs`:

```js
export default defineConfig(base, {
  rules: { 'max-lines-per-function': ['error', { max: 60 }] }
})
```

**A warning fails the step**, because it runs ESLint with `--max-warnings 0`.
ESLint skips `dist/`, `coverage/`, and the top-level `.github/` folder.

## In a repository that already has files

An existing `eslint.config.mjs` stays, and the step uses it. Import
`./eslint.base.mjs` there to use the shared rules. An existing
`eslint.config.js` stays too and takes precedence over the
`eslint.config.mjs` that the pack adds, so delete one of the two. Versions of
the same packages in `package.json` are replaced.

## What uninstall leaves

The keys in `package.json`, and an `eslint.config.mjs` that existed before.
Remove the import of `eslint.base.mjs` from it. Uninstall stops when you
edited an `eslint.config.mjs` that the pack created.

Luna does not remove merged JSON values. If `lint-staged` in `package.json`
runs `eslint`, for example because
[`foundation-web-quality`](foundation-web-quality.md) added the entries
`*.{js,mjs,cjs,jsx}` and `*.{ts,tsx,mts,cts}`, **remove those entries, or
commits of these files fail** without a configuration file. Then remove
`eslint`, `@eslint/js`, `@eslint-community/eslint-plugin-eslint-comments`,
`globals`, and `typescript-eslint` from `devDependencies`, unless you use
them yourself.
