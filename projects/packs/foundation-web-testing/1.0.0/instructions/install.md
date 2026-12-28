## Finish the web testing setup

1. Run `npm install`. Commit `package.json` and `package-lock.json`.
2. Run the tests with PowerShell 7 or later:

   ```sh
   pwsh ./test.ps1
   ```

   Files that end in `.database.test` run only when `TEST_DATABASE_URL` is
   set, and files that end in `.live.test` only when `TEST_LIVE` is `true`.
3. Replace the samples in `tests/` with your own tests.

4. Add the Vite plugin of your framework to `vitest.component.config.mjs`.

With the tier `core` or `advanced`:

5. Check the build folder and the development server in
   `playwright.config.mjs`, and download the browser:

   ```sh
   pwsh ./init.ps1
   ```

6. Build your project, and run `npm run test:e2e`. The task `test.ps1` does
   not run end-to-end tests.

## Existing configuration files

Vitest and Playwright each read one configuration file, by extension:

- Vitest: `vitest.config` with `.ts`, `.mts`, `.cts`, `.js`, `.mjs`, or
  `.cjs`, and only without one of these `vite.config` with the same extensions.
- Playwright: `playwright.config` with `.ts`, `.js`, `.mts`, `.mjs`, `.cts`,
  or `.cjs`.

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

An existing Playwright file with `.ts`, `.js`, or `.mts` wins over
`playwright.config.mjs`, and that file wins over `.cts` and `.cjs`. Keep one.
