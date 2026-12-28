# dotnet-banned-apis

```powershell
luna install dotnet-banned-apis@1.0.0
```

The pack includes `dotnet-project` and has no parameters. It adds
`eng/build/banned-apis.props`, which references the private build dependency
`Microsoft.CodeAnalysis.BannedApiAnalyzers` at 5.6.0 and supplies
`eng/build/BannedSymbols.txt` to the analyzer. An existing `Directory.Build.props`
must import `eng/build/*.props`.

A managed `.editorconfig` section makes the banned symbol diagnostic an
error. `dotnet build` rejects `DateTime.Now`, `DateTime.UtcNow`,
`DateTimeOffset.Now` and `DateTimeOffset.UtcNow` in C#. Inject a `TimeProvider`
and call `GetUtcNow()` or `GetLocalNow()` instead.

`luna uninstall dotnet-banned-apis` removes the unchanged build files and
its EditorConfig section. Restore again to update affected lock files.
