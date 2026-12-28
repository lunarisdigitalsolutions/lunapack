# foundation-web-testing

Sets up the tests of a web project: unit tests with Vitest, database and live
tests that run only when asked for, and from the `core` tier on component
tests, end-to-end tests, and automated accessibility checks.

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

## What it installs

| Pack                                            | Tier               | Adds                                                           |
| ----------------------------------------------- | ------------------ | -------------------------------------------------------------- |
| [`web-vitest`](web-vitest.md)                   | Every tier         | Unit, database, and live tests, coverage, and the `test` step  |
| [`web-component-tests`](web-component-tests.md) | `core`, `advanced` | Component tests in jsdom with Testing Library                  |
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

`./test.ps1` does not run end-to-end tests, because they need a build and a
browser. The pack adds no pipeline.

## Parameters

| Parameter        | Type   | Required | Default        | Values                                                            |
| ---------------- | ------ | -------- | -------------- | ----------------------------------------------------------------- |
| `tier`           | enum   | No       | `foundational` | `foundational`, `core`, `advanced`                                |
| `buildDirectory` | string | No       | `dist`         | The folder with the built output. Only with `core` and `advanced` |

**`advanced` installs the same as `core` in version 1.0.0.** End-to-end tests
pay off when the main flows are stable, so they are not in the default tier.
Install `core` before the first release to production at the latest.

Luna does not apply a new value to an installed pack. To move from
`foundational` to `core`, install the two other packs on their own:

```powershell
luna install web-component-tests@1.0.0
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
- **An existing configuration with another extension wins.** Vitest and
  Playwright read `*.config.ts` and `*.config.js` before `*.config.mjs`. Move
  your settings into the `.mjs` file and delete the other one, or delete the
  `.mjs` file.
- `package.json` receives scripts, `devDependencies`, and an `allowScripts`
  entry. **A value that both have gets the value of the pack**, such as a
  script `test:e2e`. The script `test` is not touched.
- `.gitignore` receives marked sections at the end.
- The install stops and changes nothing when another file that it copies
  exists with other content.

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
  and with `core` or `advanced` also `test:component`, `test:e2e`,
  `test:e2e:core`, and `test:e2e:smoke`
- From `devDependencies`: `vitest` and `@vitest/coverage-v8`, and with `core`
  or `advanced` also `jsdom`, `@testing-library/dom`,
  `@testing-library/user-event`, `@playwright/test`, and
  `@axe-core/playwright`
- From `allowScripts`: `fsevents`
