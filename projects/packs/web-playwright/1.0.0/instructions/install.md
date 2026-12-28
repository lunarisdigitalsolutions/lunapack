## Run the end-to-end tests

Run `npm install`, and then download the browser with PowerShell 7 or later:

```sh
pwsh ./init.ps1
```

Build your project, and run the tests against the built output:

```sh
npm run test:e2e
```

`npm run test:e2e:core` runs only the tests with the tag `@core`, for pull
requests. `test.ps1` does not run end-to-end tests.

Check the build folder and the development server in `playwright.config.mjs`.
An existing `playwright.config.*` file stays and is the one that Playwright
reads. The start page must have a title for the smoke test to pass.
