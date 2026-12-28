# foundation-web-testing

Sets up the tests of a web project: unit and component tests with Vitest,
database and live tests that run only when asked for, and from the `core` tier
on end-to-end tests and automated accessibility checks.

```powershell
luna install foundation-web-testing@1.0.0
luna install foundation-web-testing@1.0.0 -p tier=core
```

After the install, run `npm install` once in every clone, and then the tests
from the repository root:

```powershell
./test.ps1
```

A repository without a `package.json` gets one. The pack ships configuration,
scripts, and sample tests, and no code that runs in your application. It works
the same for TypeScript and JavaScript, so it has no `language` parameter.

## Requirements

| Requirement | Version                               | Needed by             |
| ----------- | ------------------------------------- | --------------------- |
| Node.js     | 22.22.2, 24.15.0, or 26.0.0 and later | jsdom and Vitest      |
| PowerShell  | 7 or later                            | The root task scripts |

Node.js 26, which [`web-npm-policy`](web-npm-policy.md) writes to `.nvmrc`, is
above the minimum of jsdom.

## What it installs

| Pack                                            | Tier               | Adds                                                           |
| ----------------------------------------------- | ------------------ | -------------------------------------------------------------- |
| [`web-vitest`](web-vitest.md)                   | Every tier         | Unit, database, and live tests, coverage, and the `test` step  |
| [`web-component-tests`](web-component-tests.md) | Every tier         | Component tests in jsdom with Testing Library                  |
| [`web-playwright`](web-playwright.md)           | `core`, `advanced` | End-to-end tests, a smoke test, axe checks, and an `init` step |

These packs bring [`repository-tasks`](repository-tasks.md). The pack itself
adds a marked section to `.gitignore` that ignores `node_modules/`.

## Which tests run when

| Command                  | Runs                                                                  |
| ------------------------ | --------------------------------------------------------------------- |
| `./test.ps1`             | Unit and component tests, and each opt-in tier whose setting is there |
| `npm run test:database`  | Database tests. Needs `TEST_DATABASE_URL`.                            |
| `npm run test:live`      | Live tests. Needs `TEST_LIVE` with the value `true`.                  |
| `npm run test:coverage`  | The tests of `./test.ps1` with a coverage report                      |
| `npm run test:e2e:core`  | End-to-end tests with the tag `@core`, for a pull request             |
| `npm run test:e2e`       | All end-to-end tests, for the main branch or a schedule               |
| `npm run test:e2e:smoke` | Only the smoke test of the built output                               |

A tier that is selected and has no test file fails, also in `./test.ps1`. The
live sample fails until `SAMPLE_SERVICE_URL` is set, so replace it.

`./test.ps1` does not run end-to-end tests, because they need a build and a
browser. The pack adds no pipeline.

## Parameters

| Parameter        | Type   | Required | Default        | Values                                                            |
| ---------------- | ------ | -------- | -------------- | ----------------------------------------------------------------- |
| `tier`           | enum   | No       | `foundational` | `foundational`, `core`, `advanced`                                |
| `buildDirectory` | string | No       | `dist`         | The folder with the built output. Only with `core` and `advanced` |

**`advanced` installs the same as `core` in version 1.0.0.** End-to-end tests
pay off when the main flows are stable, so they are not in the default tier.
Write `buildDirectory` with forward slashes. A backslash becomes a forward
slash at the install.
Install `core` before the first release to production at the latest.

Luna does not apply a new value to an installed pack. To move from
`foundational` to `core`, install the other pack on its own:

```powershell
luna install web-playwright@1.0.0
```

## Install next to other packs

The pack installs next to [`starter-repository`](starter-repository.md) and
[`foundation-web-quality`](foundation-web-quality.md). Shared parts are
installed once, and the installed files pass the lint task:

```powershell
luna install starter-repository@1.0.0 -p projectName="My project"
luna install foundation-web-quality@1.0.0
luna install foundation-web-testing@1.0.0 -p tier=core
```

The rules of ESLint that read types need every TypeScript test in
`tsconfig.json`. The `tsconfig.json` of `web-typescript-config` includes them.

## In a repository that already has files

- `vitest.config.mjs`, `vitest.component.config.mjs`, `playwright.config.mjs`,
  and test files with the name of a sample stay as they are.
- Vitest and Playwright each read
  [one configuration file](#existing-configuration-files).
- `package.json` receives scripts, `devDependencies`, and an `allowScripts`
  entry. **A value that both have gets the value of the pack**: an npm script
  with the same name, such as `test:e2e`, and the version of a package that you
  have already, such as `vitest`. The script `test` is not touched.
- `.gitignore` receives marked sections at the end.
- The install stops and changes nothing when another file that it copies
  exists with other content.

### Existing configuration files

| Tool       | Reads the first of                                                                                                      |
| ---------- | ----------------------------------------------------------------------------------------------------------------------- |
| Vitest     | `vitest.config` with `.ts`, `.mts`, `.cts`, `.js`, `.mjs`, `.cjs`, and without one, `vite.config` with the same endings |
| Playwright | `playwright.config` with `.ts`, `.js`, `.mts`, `.mjs`, `.cts`, `.cjs`                                                   |

The `test` task, the `init` task, and the `test:e2e` scripts print a warning
when a second file is there.

**With an existing `vitest.config.ts`, `.mts`, `.cts`, or `.js`, `./test.ps1`
fails until you merge `./vitest.base.mjs` into that file.** Then delete
`vitest.config.mjs`:

```ts
import { defineConfig, mergeConfig } from 'vitest/config'

import base from './vitest.base.mjs'

export default mergeConfig(base, defineConfig({ test: {} /* yours */ }))
```

Its types are in `vitest.base.d.mts`. With a `vite.config` file, the new
`vitest.config.mjs` hides its plugins, aliases, and `test` settings. Import
that file in `vitest.config.mjs` and merge it.

An existing Playwright file with `.ts`, `.js`, or `.mts` wins over
`playwright.config.mjs`, and that file wins over one with `.cts` or `.cjs`.
Keep one of the two.

### ESLint and the reports

The ESLint configuration of [`web-eslint-config`](web-eslint-config.md) ignores
`coverage/`, but not the reports of Playwright. `./lint.ps1` skips them,
because Git ignores them. For `npx eslint .` and your editor, add them to
`eslint.config.mjs`:

```js
import { defineConfig, globalIgnores } from 'eslint/config'

import base from './eslint.base.mjs'

export default defineConfig(
  base,
  globalIgnores(['playwright-report/', 'test-results/'])
)
```

## Limits

- The accessibility checks find only some problems. See
  [`web-playwright`](web-playwright.md#accessibility-checks).
- No database is installed or started.
- There is no limit for the coverage. The report is for the review.
- The component sample uses no framework. You add the adapter of yours.

## What uninstall leaves

`luna uninstall foundation-web-testing` removes the marked sections and the
copied files. Uninstall stops and changes nothing when you edited a file that
Luna created, which is normal for the configuration files and the samples.
Save your version, restore the file to its content right after the install,
uninstall, and put your version back.

Luna does not remove merged JSON values. Remove these from `package.json`,
unless you use them yourself, and run `npm install`:

- From `scripts`: `test:unit`, `test:database`, `test:live`, `test:coverage`,
  `test:component`, and with `core` or `advanced` also `test:e2e`,
  `test:e2e:core`, and `test:e2e:smoke`
- From `devDependencies`: `vitest`, `@vitest/coverage-v8`, `jsdom`,
  `@testing-library/dom`, and `@testing-library/user-event`, and with `core`
  or `advanced` also `@playwright/test` and `@axe-core/playwright`
- From `allowScripts`: `fsevents`
