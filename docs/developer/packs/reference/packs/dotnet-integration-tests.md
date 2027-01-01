# dotnet-integration-tests

Runs integration and API tests against a real database in a container. Each
test gets a clean database of its own, so tests run in parallel.

```powershell
luna install dotnet-integration-tests@1.0.1
luna install dotnet-integration-tests@1.0.1 -p testDatabase=postgresql
```

| Parameter      | Type | Default     | Values                    |
| -------------- | ---- | ----------- | ------------------------- |
| `testDatabase` | enum | `sqlserver` | `sqlserver`, `postgresql` |

The tests need Docker or a compatible engine that runs Linux containers, and
fail without one. The pack includes [`dotnet-testing`](dotnet-testing.md).

## What it adds

Projects that end in `.IntegrationTests` or `.ApiTests` get
[Testcontainers](https://dotnet.testcontainers.org/),
[Respawn](https://github.com/jbogard/Respawn), `TUnit.AspNetCore`, and the
database driver. They also compile the files in `eng/testing/integration/`,
which have the namespace `IntegrationTesting`. No product project uses them.
These helpers are C#. An F# or Visual Basic test project gets the packages, and
writes its own helpers. C# projects can disable implicit usings.

Only the two test roles receive defaults for the selected driver and
container. A version declared before the import in `Directory.Packages.props`
wins. If the application references `Npgsql` or `Microsoft.Data.SqlClient`,
give it its own central version, including when upgrading from `1.0.0`.

One container starts for each test project. A test takes a free database from a
pool, or a new one when none is free. Respawn deletes the rows before the next
test uses it. Your test keeps its lease through `DisposeAsync`; TUnit returns
the database when it disposes the test context.

`TEST_DATABASE_IMAGE` selects another image, for example the version that you
use in production.

## Create the tables

Write one class for each schema. With Entity Framework Core, call
`MigrateAsync` here. `ShopContext` stands for your own context:

```csharp
public class ShopSchema : IDatabaseSchema
{
    public async Task CreateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new ShopContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);
    }
}
```

A reset empties every table except those in `TablesToKeep`. The default is
`__EFMigrationsHistory`. Add the tables with reference data, and keep the
history table in the list.

## Test with a database

```csharp
public class OrderTests : DatabaseTest<ShopSchema>
{
    [Test]
    public async Task A_new_order_is_stored()
    {
        await using var context = new ShopContext(ConnectionString);
        // Use the context.
    }
}
```

## Test the API

`TestWebApplicationFactory` is the `WebApplicationFactory` of
[TUnit](https://tunit.dev/docs/examples/aspnet). Replace calls to external
services in it. The test assembly needs access to the application's entry
point. For a web app with top-level statements, put this at the end of the
app's `Program.cs` to make that access explicit:

```csharp
public partial class Program;
```

In the API test project:

```csharp
public class ShopFactory : TestWebApplicationFactory<Program>;

public class OrderApiTests : DatabaseApiTest<ShopFactory, Program, ShopSchema>
{
    [Test]
    public async Task An_empty_order_is_rejected()
    {
        using var client = Factory.CreateClient();
        // Send a request.
    }
}
```

The application reads the database from `ConnectionStrings:Default`. Override
`ConnectionName` for another name.

`luna uninstall dotnet-integration-tests` removes the files of the pack. Tests
that use them do not compile any more.
