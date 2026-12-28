## Finish the web quality setup

1. Install the Node.js version in `.nvmrc`, for example with `nvm install`.
2. Run `npm install`. It also enables the Git hooks. Commit `package.json` and
   `package-lock.json`. Pipelines run `npm ci`.
3. Run the tasks with PowerShell 7 or later:

   ```sh
   pwsh ./format.ps1
   pwsh ./lint.ps1
   ```

4. Check the installed packages. Both scripts need the network:

   ```sh
   pwsh ./eng/security/dependency-scan.ps1
   pwsh ./eng/security/npm-signatures.ps1
   ```

Luna did not change a `tsconfig.json`, `eslint.config.mjs`,
`stylelint.config.mjs`, or `.nvmrc` that existed before the install. Let
`tsconfig.json` extend `./tsconfig.base.json`, and import `./eslint.base.mjs`
in `eslint.config.mjs`, to use the shared settings.

Add the ESLint plugin of your framework to `eslint.config.mjs`. The
accessibility rules read HTML files only, not JSX or framework templates.
