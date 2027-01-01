# dotnet-coverage

Collects line and branch coverage each time the .NET tests run.

```powershell
luna install dotnet-coverage@1.0.1
```

The pack has no parameters. It includes [`dotnet-testing`](dotnet-testing.md)
and uses the coverage extension that comes with TUnit.

`dotnet test` writes one Cobertura file for each unit, integration, and API
test project. Architecture tests write none. `./test.ps1` puts the files in
`artifacts/test-results/` and prints a table:

```text
Tests          Covers Lines   Branches
-----          ------ -----   --------
Shop.UnitTests Shop   100.0 % 75.0 %
```

There is no limit, and a low value never fails the task. Coverage shows what no
test runs, and not that the tests are good. A missing report does fail the
task. The values are for one test project each and are not added up.

`eng/testing/coverage.config` leaves out assemblies whose name ends in `Tests`.
Publish the Cobertura files from your pipeline to see them in a pull request.

`luna uninstall dotnet-coverage` removes the files of the pack.
