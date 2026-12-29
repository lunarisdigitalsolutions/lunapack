# dotnet-architecture-tests

Adds [ArchUnitNET](https://github.com/TNG/ArchUnitNET) to the projects that end
in `.ArchitectureTests`, to check layers and dependencies as tests.

```powershell
luna install dotnet-architecture-tests@1.0.0
```

The pack has no parameters. It includes [`dotnet-testing`](dotnet-testing.md).
It has no rules, because they depend on your projects. Reference the projects
to check, and write each rule as a test:

```csharp
using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.TUnit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Shop.ArchitectureTests;

public class LayerTests
{
    private static readonly Architecture Shop = new ArchLoader()
        .LoadAssemblies(typeof(Price).Assembly, typeof(HttpClient).Assembly)
        .Build();

    [Test]
    public void The_domain_does_not_use_http() =>
        Types()
            .That()
            .ResideInNamespace("Shop")
            .Should()
            .NotDependOnAny(Types().That().ResideInNamespace("System.Net.Http"))
            .Check(Shop);
}
```

Load the assemblies on both sides of a rule. The
[ArchUnitNET guide](https://archunitnet.readthedocs.io/en/latest/guide/) has
more rules, also against cycles.

`luna uninstall dotnet-architecture-tests` removes the files of the pack.
