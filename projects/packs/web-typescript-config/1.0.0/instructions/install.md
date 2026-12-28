## Check the types

Run `npm install`, and then the lint task:

```sh
pwsh ./lint.ps1
```

`tsconfig.json` belongs to the project. When the file existed before the
install, Luna did not change it. Add this line to it to get the strict options,
and correct what the lint task then reports:

```json
"extends": "./tsconfig.base.json"
```
