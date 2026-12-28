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

An existing `vitest.config.*` file stays and is the one that Vitest reads.
Merge `./vitest.base.mjs` into it to use the tiers.
