## Enable the ignore file in each clone

Git reads `.git-blame-ignore-revs` only when a clone is configured for it. Run
this once in every clone, from the repository root:

```sh
git config blame.ignoreRevsFile .git-blame-ignore-revs
```

The setting is local to the clone, so every developer runs it once. Do not set
it with `--global`: `git blame` then fails in every repository that has no file
with this name.

After a bulk formatting commit is merged, add its full commit hash to
`.git-blame-ignore-revs`, with a comment line that says what the commit did.
