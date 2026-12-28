# web-playwright

Runs end-to-end tests with [Playwright](https://playwright.dev/), a smoke test
of the built output, and automated accessibility checks with
[axe](https://github.com/dequelabs/axe-core).

```powershell
luna install web-playwright@1.0.0
luna install web-playwright@1.0.0 -p buildDirectory=build
```

Run `npm install`, and download the browser once with PowerShell 7:

```powershell
./init.ps1
```

Build your project, then run the tests:

```powershell
npm run test:e2e
```

## Parameters

| Parameter        | Type   | Required | Default | Content                                                        |
| ---------------- | ------ | -------- | ------- | -------------------------------------------------------------- |
| `buildDirectory` | string | No       | `dist`  | The folder with the built output. Written to the configuration |

Write the folder with forward slashes. A backslash becomes a forward slash at
the install. Use forward slashes also when you edit the configuration.

## What it installs

| File                                          | Owner       | Content                                                |
| --------------------------------------------- | ----------- | ------------------------------------------------------ |
| `playwright.base.mjs`, `.d.mts`               | The pack    | The shared settings and their types                    |
| `playwright.config.mjs`                       | The project | The build folder, the development server, the browsers |
| `tests/e2e/smoke.spec.mjs`                    | The project | The start page loads without an error                  |
| `tests/e2e/accessibility.spec.mjs`            | The project | axe finds nothing on the start page                    |
| `eng/testing/axe.cjs`, `axe.d.cts`            | The pack    | The accessibility check and its types                  |
| `eng/testing/serve-build.mjs`                 | The pack    | A server for static files, without dependencies        |
| `eng/testing/install-browsers.mjs`            | The pack    | The download of the browsers                           |
| `eng/testing/check-config.mjs`                | The pack    | The warning about a second configuration file          |
| `eng/tasks/init.d/60-playwright-browsers.ps1` | The pack    | The step of the `init` task                            |
| Keys in `package.json`                        | Shared      | Playwright and axe at exact versions, three scripts    |
| A section in `.gitignore`                     | Shared      | `playwright-report/` and `test-results/`               |

The pack also installs [`repository-tasks`](repository-tasks.md). The `test`
task does not run end-to-end tests.

## Choose the server

| Environment                | The tests run against                                                                 |
| -------------------------- | ------------------------------------------------------------------------------------- |
| Nothing set                | The built output, on port 4173. `E2E_PORT` changes the port.                          |
| `E2E_SERVER=dev`           | `dev` in the configuration. A server that already runs is used, except in a pipeline. |
| `E2E_BASE_URL=https://...` | That address. Playwright starts nothing.                                              |

The included server is for static output. For a project with a server of its
own, name the command in `playwright.config.mjs`:

```js
build: {
  command: 'npm run preview',
  url: 'http://localhost:4173/'
}
```

Set `singlePage: true` when the client handles the routes. A path without a
file then gets the start page. `E2E_BASE_URL` with a path needs a slash at the
end, and tests open `./page`, not `/page`.

## Tags

| Tag      | Use                                                                              |
| -------- | -------------------------------------------------------------------------------- |
| `@core`  | The few journeys that every pull request checks: `npm run test:e2e:core`         |
| `@smoke` | The built output starts: `npm run test:e2e:smoke`. Not run with `E2E_SERVER=dev` |

```js
test('a visitor can sign in', { tag: '@core' }, async ({ page }) => {
```

Keep the end-to-end tests to the journeys that matter most, and test
variations with unit or component tests. A script fails when no test has its
tag.

The smoke test opens the start page. It fails on an error in a script, on a
response with status 400 or higher, and on an empty title.

## Accessibility checks

```js
import { expectNoAxeViolations } from '../../eng/testing/axe.cjs'

await expectNoAxeViolations(page)
await expectNoAxeViolations(page, { include: 'form' })
```

The check covers the page as it is at that moment, so open a menu or dialog
first to check it. It runs the axe rules with the tags for WCAG 2.0, 2.1, and
2.2, levels A and AA. `disableRules` turns rules off by ID.

**A check without a finding does not mean that a page is accessible or meets a
standard.** A tool cannot tell whether a text alternative is right, whether
the focus order makes sense, or whether a person can finish a task with a
keyboard or a screen reader. Test these by hand. The report has the elements
that axe could not decide on, in the attachment `axe-results`.

## Browsers

`./init.ps1` downloads the browsers of `playwright.config.mjs`. Add `firefox`
or `webkit` to `browsers` there, and run it again. No package of this pack
downloads a browser during `npm install`. The `allowScripts` entry denies the
install script of `fsevents`, a package for macOS that does not need it.

## In a pipeline

The pack adds no workflow. These are the steps for one:

```powershell
npm ci
./init.ps1
npm run build
npm run test:e2e:core
```

- With `CI` set, the download is the smaller Chromium without a window, and
  `test.only` fails the run.
- The Ubuntu images of GitHub have the system libraries for Chromium. On other
  Linux systems, set `E2E_INSTALL_DEPS=true` for `./init.ps1`. It needs root
  rights.
- Upload `playwright-report/` (HTML report) and `test-results/` (traces and
  screenshots of failed tests) also when the step fails. A trace can contain
  data that a test typed, so use test accounts only.
- A failed test is not repeated. A test that passes only sometimes needs a
  correction.

## In a repository that already has files

An existing `playwright.config.mjs` stays. Playwright reads one configuration
file: the first of `playwright.config` with the extension `.ts`, `.js`, `.mts`,
`.mjs`, `.cts`, or `.cjs`. So an existing `.ts`, `.js`, or `.mts` file wins over
the file that the pack adds, and that file wins over an existing `.cts` or
`.cjs` file. Keep one of the two. `./init.ps1` and the `test:e2e` scripts print
a warning when both are there. `./init.ps1` reads the browsers from the `.mjs`
file only.

`package.json` receives the scripts and packages of the pack. **An npm script
with the same name, such as `test:e2e`, and the version of the same package are
replaced.**

The ESLint configuration of [`web-eslint-config`](web-eslint-config.md) does
not ignore `playwright-report/` and `test-results/`. See
[ESLint and the reports](foundation-web-testing.md#eslint-and-the-reports).

## What uninstall leaves

The downloaded browsers, and the keys in `package.json`: the scripts
`test:e2e`, `test:e2e:core`, and `test:e2e:smoke`, the packages
`@playwright/test` and `@axe-core/playwright`, and `fsevents` in
`allowScripts`. Uninstall stops when you edited a file that the pack created.
