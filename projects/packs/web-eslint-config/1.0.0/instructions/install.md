## Lint JavaScript and TypeScript

Run `npm install`, and then the tasks:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

The shared rules are in `eslint.base.mjs`. Add the plugin of your framework
and the rules of your project to `eslint.config.mjs`. When that file existed
before the install, Luna did not change it. Import `eslint.base.mjs` there to
use the shared rules. An `eslint.config.js` takes precedence over
`eslint.config.mjs`.
