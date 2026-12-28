## Test components

Run `npm install`, and then the test task with PowerShell 7 or later:

```sh
pwsh ./test.ps1
```

Files that end in `.component.test` or `.component.spec` before the extension
run in jsdom. The sample in `tests/component/` uses no framework.

To test the components of a framework, add its Vite plugin to
`vitest.component.config.mjs` and install its Testing Library package, for
example `@testing-library/react`, `@testing-library/vue`, or
`@testing-library/svelte`.
