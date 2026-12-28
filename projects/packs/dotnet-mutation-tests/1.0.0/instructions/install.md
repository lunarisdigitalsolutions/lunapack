## Run mutation tests on demand

Restore the tools, and name one unit test project of critical code:

```sh
pwsh ./init.ps1
pwsh ./eng/testing/mutation-tests.ps1 tests/Shop.UnitTests/Shop.UnitTests.csproj
```

The report is in `artifacts/mutation/`. The score never fails the script.
Changes to the settings go in `stryker-config.json`.
