# web-typescript-config

Adds strict TypeScript options and a step of the `lint` task that checks the
types.

```powershell
luna install web-typescript-config@1.0.0
```

Run `npm install` and then `./lint.ps1`. The step needs PowerShell 7.

## What it installs

| File                                      | Owner       | Content                                               |
| ----------------------------------------- | ----------- | ----------------------------------------------------- |
| `tsconfig.base.json`                      | The pack    | The strict options, and nothing else                  |
| `tsconfig.json`                           | The project | Extends the base file. Target, modules, and file list |
| `eng/tasks/lint.d/20-typescript.ps1`      | The pack    | The lint step                                         |
| A key in `package.json`                   | Shared      | `typescript` at 6.0.3                                 |
| A section in `.gitignore`                 | Shared      | `*.tsbuildinfo`                                       |
| [`repository-tasks`](repository-tasks.md) | That pack   | The root task scripts                                 |

`tsconfig.base.json` sets `strict`, `noUncheckedIndexedAccess`,
`exactOptionalPropertyTypes`, `noImplicitOverride`, `noImplicitReturns`, and
`noFallthroughCasesInSwitch`. It says nothing about modules or output, so it
fits a bundler, a Node.js service, and a library.

The `tsconfig.json` is a starting point for a project whose bundler writes the
JavaScript: `noEmit`, `module` with the value `preserve`, and
`moduleResolution` with the value `bundler`. It includes every TypeScript file
outside `node_modules`, `dist`, and `coverage`. Change it for your project.
TypeScript 6 loads no `@types` package on its own, so name the ones you need
in `types`.

**With the default `tsconfig.json`, an import of a Node.js module such as
`node:fs` fails the type check.** To use Node.js APIs, run
`npm install --save-dev @types/node`, with the major version of your
Node.js, and add `"types": ["node"]` to `compilerOptions`.

The version is 6.0.3 because typescript-eslint 8.77.0 does not support
TypeScript 6.1 or later yet.

## What the step checks

The step runs `tsc --noEmit` for the whole project, in every scope, because a
change in one file can break another one. It does nothing when no TypeScript
file is in scope or the project has none. A deleted file also counts: with
`-Scope staged` the step looks for staged deletions, and with `-Scope changed`
it always checks, because it cannot see what was deleted. The root task runs
no step at all when a scope holds only deletions, so run `./lint.ps1` without
a scope in your pipeline. When `tsconfig.json` has `references`, the step runs
`tsc --build --noEmit`, which follows them.

It does not read `.vue` or `.svelte` files. Use the type check of the
framework for those.

## In a repository that already has a tsconfig.json

Luna keeps the file and does not change it. The step then checks the project
with **your** options, and prints a warning when they do not set `strict`. The
warning does not fail the task. To use the strict options, add this line and
correct what the step reports:

```json
"extends": "./tsconfig.base.json"
```

An existing `typescript` version in `package.json` is replaced by 6.0.3.

## What uninstall leaves

The key in `package.json`, and a `tsconfig.json` that existed before. Remove
the `extends` line from it, because `tsconfig.base.json` is deleted. Uninstall
stops when you edited a `tsconfig.json` that the pack created.
