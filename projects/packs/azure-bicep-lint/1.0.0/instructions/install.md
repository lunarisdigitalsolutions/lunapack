## Lint the Bicep files

Install the [Bicep CLI](https://aka.ms/bicep-install), or run
`az bicep install`. Then lint every `.bicep` file in `eng/infrastructure/`:

```sh
pwsh ./lint.ps1
```

Luna keeps an `eng/infrastructure/bicepconfig.json` that already existed. In
that case, set these rules below `analyzers.core.rules` yourself:

```json
{
  "no-hardcoded-location": { "level": "error" },
  "outputs-should-not-contain-secrets": { "level": "error" },
  "secure-parameter-default": { "level": "error" },
  "secure-secrets-in-params": { "level": "error" },
  "use-recent-api-versions": { "level": "warning" }
}
```

Bicep reads only the nearest `bicepconfig.json` and does not merge two files.
When the repository has one in a folder above, such as the root, copy its
settings into `eng/infrastructure/bicepconfig.json`, for example module
aliases.
