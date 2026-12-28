## Name the test projects by role

The .NET 10 SDK is needed. End the name of each test project with `.UnitTests`,
`.IntegrationTests`, `.ApiTests` or `.ArchitectureTests`. The name adds the
packages. Reference only the project under test, and run the tests:

```sh
pwsh ./test.ps1
```

`Directory.Build.props` must import `eng/build/*.props`, and
`Directory.Packages.props` must import `eng/packages/*.props`. Luna keeps files
that already existed, so add the imports there.

A project that sets up its own tests, for example with another test framework,
needs `<TestRole>custom</TestRole>` in its project file.

Restore the solution, and commit the changed `packages.lock.json` files.
