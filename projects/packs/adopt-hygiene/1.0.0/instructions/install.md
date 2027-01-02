From the Git repository root, restore the existing Prettier and Husky
dependencies. The check requires a root `package.json` and
`node_modules/prettier`, even if the application has a separate manifest in a
subdirectory. If the tools are missing and you use npm 11.21.3 or later, add
them from the root (omit any tool already pinned there):

```shell
npm install --save-dev --save-exact --min-release-age=5 prettier@3.10.3 husky@9.1.7
```

Keep any existing `prepare` command, and add Husky to your restore workflow if
it does not already run. With a locally installed Husky and no other Git hook
dispatcher to preserve, run `npm exec --no -- husky` once to activate Husky
in this clone. Move the entire marked adoption section before existing hook
commands that can exit early or modify staged files. Save the hook as
installed so you can undo the move before uninstalling. If you use another
hook dispatcher, call `node eng/hygiene/check-format.mjs --hook` from it and
propagate its exit status.

From a clean checkout, run `node eng/hygiene/check-format.mjs --verify-hook`.
It runs the configured Git pre-commit hook with a deliberate failure. Only
rely on hook enforcement after this verification passes.

Run `node eng/hygiene/check-format.mjs --mode report` for a first report. The
check reads the Git index. Stage any edits you want included; the command never
writes or stages a file. See the `adopt-hygiene` pack page for rollout and CI
examples.
