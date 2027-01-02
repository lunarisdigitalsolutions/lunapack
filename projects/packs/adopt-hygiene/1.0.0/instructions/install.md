From the repository root, restore its existing Prettier and Husky dependencies.
If they are missing and you use npm 11.21.3 or later, add them from the
repository's package manifest directory:

```shell
npm install --save-dev --save-exact --min-release-age=5 prettier@3.10.3 husky@9.1.7
```

Keep any existing `prepare` command, and add Husky to your restore workflow if
it does not already run. With a locally installed Husky and no other Git hook
dispatcher to preserve, run `npm exec --no -- husky` once to activate it in
this clone. If the repository already has a hook dispatcher, add the check
command to it instead.

Run `node eng/hygiene/check-format.mjs --mode report` for a first report. The
check reads the Git index. Stage any edits you want included; the command never
writes or stages a file. See the `adopt-hygiene` pack page for rollout and CI
examples.
