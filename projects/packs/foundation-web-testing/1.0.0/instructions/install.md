## Finish the web testing setup

1. Run `npm install`. Commit `package.json` and `package-lock.json`.
2. Run the tests with PowerShell 7 or later:

   ```sh
   pwsh ./test.ps1
   ```

   Files that end in `.database.test` run only when `TEST_DATABASE_URL` is
   set, and files that end in `.live.test` only when `TEST_LIVE` is `true`.
3. Replace the samples in `tests/` with your own tests.

With the tier `core` or `advanced`:

4. Add the Vite plugin of your framework to `vitest.component.config.mjs`.
5. Check the build folder and the development server in
   `playwright.config.mjs`, and download the browser:

   ```sh
   pwsh ./init.ps1
   ```

6. Build your project, and run `npm run test:e2e`. The task `test.ps1` does
   not run end-to-end tests.

Luna did not change a `vitest.config.*` or `playwright.config.*` file that
existed before the install. That file is the one that the tool reads.
