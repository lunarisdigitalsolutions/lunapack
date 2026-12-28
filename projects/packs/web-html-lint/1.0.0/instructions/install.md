## Check HTML

Run `npm install`, and then the tasks:

```sh
pwsh ./format.ps1
pwsh ./lint.ps1
```

The step reads complete HTML files. Templates with the syntax of a framework,
such as Angular templates, need the linter of that framework. List them in
`.htmlvalidateignore`, which has the format of `.gitignore`.
