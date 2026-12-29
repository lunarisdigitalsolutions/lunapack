# dotnet-mutation-tests

Changes the code of a project with
[Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) and
shows which changes its unit tests do not notice.

```powershell
luna install dotnet-mutation-tests@1.0.0
pwsh ./init.ps1
pwsh ./eng/testing/mutation-tests.ps1 tests/Shop.UnitTests/Shop.UnitTests.csproj
```

The pack has no parameters. It includes [`dotnet-testing`](dotnet-testing.md)
and [`dotnet-tools`](dotnet-tools.md), and adds Stryker.NET 5.2.0 to
`dotnet-tools.json`.

**The result is advisory.** A change that no test notices does not fail the
script. A build or a test that fails does. The run is slow, so `./test.ps1`
does not start it. Use it on demand or on a schedule for code where a missed
defect is expensive.

- Add `-Project Shop.csproj` when the test project references more than one
  project.
- The HTML and JSON reports are in `artifacts/mutation/`, which `.gitignore`
  leaves out.
- `stryker-config.json` is yours to change. An existing file stays. It needs
  `"test-runner": "mtp"`, because TUnit does not run on VSTest. Stryker.NET
  calls this runner a preview, so check a surprising result by hand.

## What uninstall leaves

The entries `dotnet-stryker` and `csharpier` in `dotnet-tools.json`. Remove one
with `dotnet tool uninstall dotnet-stryker`. Uninstall stops when you edited a
`stryker-config.json` that the pack created.
