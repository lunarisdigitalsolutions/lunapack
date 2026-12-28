## Run the tests

Run `npm install`, and then the test task with PowerShell 7 or later:

```sh
pwsh ./test.ps1
```

It runs the unit tests: files that end in `.test` or `.spec` before the
extension. Files that end in `.database.test` run only when
`TEST_DATABASE_URL` is set, and files that end in `.live.test` only when
`TEST_LIVE` is `true`.

`tests/` has one sample for each kind. Replace them with your own tests.
`npm run test:coverage` writes a coverage report to `coverage/`.

Vitest reads one configuration file: the first of `vitest.config` with the
extension `.ts`, `.mts`, `.cts`, `.js`, `.mjs`, or `.cjs`, and only without
one of these a `vite.config` file with one of the same extensions.

**With an existing `vitest.config.ts`, `.mts`, `.cts`, or `.js`, the test task
fails until you merge `./vitest.base.mjs` into that file.** Then delete
`vitest.config.mjs`:

```ts
import { defineConfig, mergeConfig } from 'vitest/config'

import base from './vitest.base.mjs'

export default mergeConfig(base, defineConfig({ test: {} /* yours */ }))
```

With a `vite.config` file, `vitest.config.mjs` hides its plugins, aliases, and
`test` settings. Import that file in `vitest.config.mjs` and merge it.