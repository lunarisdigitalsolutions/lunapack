## Run and extend the repository tasks

The root scripts need PowerShell 7 or later. Check that it is installed:

```sh
pwsh --version
```

Run a task from the repository root, for example `pwsh ./lint.ps1`. A task
reports that there is nothing to do until it has a step script.

Add your own steps as `*.ps1` files in `eng/tasks/<task>.d/`, for example
`eng/tasks/test.d/50-unit-tests.ps1`. `eng/tasks/README.md` describes what a
step receives and when it fails. Call the same root scripts from your
pipeline, so that it runs the same steps as a developer.
