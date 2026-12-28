# web-vitest

Runs unit tests with [Vitest](https://vitest.dev/) from the root `test` task,
and database and live tests when the environment asks for them.

```powershell
luna install web-vitest@1.0.0
```

Run `npm install`, then `./test.ps1`. The step needs PowerShell 7, and Vitest
needs Node.js 22.12, 24, or 26 and later. The pack works for TypeScript and
JavaScript.

## The tiers

The name of a file selects its tier. The folder does not matter, so a test can
be next to the code or in `tests/`. `.spec` works like `.test`.

| Tier     | Files                  | May use                         | Runs                            |
| -------- | ---------------------- | ------------------------------- | ------------------------------- |
| Unit     | Every other `*.test.*` | Memory only: no network or disk | Always                          |
| Database | `*.database.test.*`    | A test database                 | When `TEST_DATABASE_URL` is set |
| Live     | `*.live.test.*`        | External services               | When `TEST_LIVE` is `true`      |

Nothing stops a unit test from using the network. The tier is a rule for the
team. The report marks a unit test that takes longer than 100 ms.

```powershell
$env:TEST_DATABASE_URL = 'postgres://localhost:5432/test'
./test.ps1
```

- Without its setting, `./test.ps1` skips a tier and says so.
  `npm run test:database` and `npm run test:live` run one tier alone, and
  **fail without the setting**, so a pipeline cannot pass without the tests that
  it asks for.
- `TEST_LIVE` stops with an error on a pull request in GitHub Actions and Azure
  Pipelines. Use it in a scheduled run.
- A run that finds no test fails. A selected tier without a test file fails
  too, also when other tiers have tests. A failed test is not repeated.
- Without [`web-component-tests`](web-component-tests.md), a file
  `*.component.test.*` runs as a unit test.

### Database tests

The pack installs and starts no database. Start one, for example in a
container, and set its address. Vitest runs test files at the same time, so
give each file its own database or schema, or roll back each test.

## What it installs

| File                             | Owner       | Content                                             |
| -------------------------------- | ----------- | --------------------------------------------------- |
| `vitest.base.mjs`, `.d.mts`      | The pack    | The tiers, the coverage reports, and their types    |
| `vitest.config.mjs`              | The project | Merges the base. Add plugins, aliases, and settings |
| `tests/**/sample.*`              | The project | One sample for each tier. Replace them              |
| `eng/tasks/test.d/50-vitest.ps1` | The pack    | The step of the `test` task                         |
| Keys in `package.json`           | Shared      | Vitest at an exact version, and four scripts        |
| A section in `.gitignore`        | Shared      | `coverage/`                                         |

The pack also installs [`repository-tasks`](repository-tasks.md). The database
sample only opens a connection. An address without a port gets the default port
of its scheme. The live sample fails until `SAMPLE_SERVICE_URL` is set.

**Replace the unit sample before you delete it**: `./test.ps1` fails in a
project without any test.

npm adds [Vite](https://vite.dev/), which Vitest needs, when the project does
not have it. The `allowScripts` entry denies the install script of `fsevents`,
a package for macOS that has its compiled file already. Without the entry,
`npm install` stops on macOS with
[`web-npm-policy`](web-npm-policy.md).

## Coverage

`npm run test:coverage` writes a text report, and HTML, LCOV, and JSON files
to `coverage/`. The report has branches next to lines, and it includes files
in `src/` that no test loads. Change that folder in `vitest.config.mjs`. There
is no minimum, because a percentage does not show that the tests are good.

## TypeScript

Vitest runs TypeScript and does not check its types. A test that reads
`process.env` or a Node.js module needs `@types/node` for the type check.

## In a repository that already has files

An existing `vitest.config.mjs` stays. Vitest reads one configuration file: the
first of `vitest.config` with the extension `.ts`, `.mts`, `.cts`, `.js`,
`.mjs`, or `.cjs`, and only without one of these a `vite.config` file with one
of the same extensions. `./test.ps1` prints a warning when a second file is
there.

**With an existing `vitest.config.ts`, `.mts`, `.cts`, or `.js`, `./test.ps1`
fails until you merge `./vitest.base.mjs` into that file.** Then delete
`vitest.config.mjs`. Do the same in an existing `vitest.config.mjs` or `.cjs`:

```ts
import { defineConfig, mergeConfig } from 'vitest/config'

import base from './vitest.base.mjs'

export default mergeConfig(base, defineConfig({ test: {} /* yours */ }))
```

With a `vite.config` file, the new `vitest.config.mjs` hides its plugins,
aliases, and `test` settings. Import that file in `vitest.config.mjs` and merge
it.

`package.json` receives the scripts and packages of the pack. **An npm script
with the same name and the version of the same package are replaced.**

## What uninstall leaves

The keys in `package.json`: the scripts `test:unit`, `test:database`,
`test:live`, and `test:coverage`, the packages `vitest` and
`@vitest/coverage-v8`, and `fsevents` in `allowScripts`. Uninstall stops when
you edited a file that the pack created.
