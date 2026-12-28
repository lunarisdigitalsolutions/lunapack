# web-component-tests

Adds component tests to [`web-vitest`](web-vitest.md). They run in
[jsdom](https://github.com/jsdom/jsdom), a browser environment without a
browser, and find elements as a user does with
[Testing Library](https://testing-library.com/).

```powershell
luna install web-component-tests@1.0.0
```

Run `npm install`, then `./test.ps1`. Files with the name `*.component.test.*`
or `*.component.spec.*` run with the unit tests. `npm run test:component` runs
them alone. jsdom needs Node.js 22.22.2, 24.15.0, or 26 and later, so Node.js
26 of [`web-npm-policy`](web-npm-policy.md) is above the minimum.

## What it installs

| File                                        | Owner       | Content                                         |
| ------------------------------------------- | ----------- | ----------------------------------------------- |
| `vitest.component.config.mjs`               | The project | The jsdom environment, and a place for plugins  |
| `tests/component/sample.component.test.mjs` | The project | A sample without a framework. Replace it        |
| Keys in `package.json`                      | Shared      | jsdom and Testing Library, and `test:component` |

`package.json` receives these keys. **An npm script with the same name and the
version of the same package are replaced.**

## Add your framework

The pack has no adapter for a framework, and only the sample without a
framework is tested. Two steps connect yours:

1. Add its Vite plugin to `plugins` in `vitest.component.config.mjs`. Vitest
   does not pass the plugins of `vitest.config.mjs` on to this file.
2. Install its Testing Library package, for example `@testing-library/react`,
   `@testing-library/vue`, or `@testing-library/svelte`, and use its `render`
   function in the tests.

Read in the documentation of that package how it removes a component after
each test. Some packages do so on their own only when `globals` is `true` in
the `test` settings.

Astro components render on the server. Test them with the
[container API](https://docs.astro.build/en/reference/container-reference/) of
Astro, or with end-to-end tests.

## Limits

jsdom has no layout and does not draw. Test sizes, scrolling, and visibility
through styles with [`web-playwright`](web-playwright.md).

## What uninstall leaves

The keys in `package.json`: the script `test:component`, and the packages
`jsdom`, `@testing-library/dom`, and `@testing-library/user-event`. Uninstall
stops when you edited a file that the pack created.
