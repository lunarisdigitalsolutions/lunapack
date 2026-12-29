using Microsoft.AspNetCore.Hosting;
using TUnit.AspNetCore;

namespace IntegrationTesting;

/// <summary>
/// A test that hosts the application in the test process, with a database of
/// its own. Derive the factory from TestWebApplicationFactory.
/// </summary>
public abstract class DatabaseApiTest<TFactory, TEntryPoint, TSchema>
    : WebApplicationTest<TFactory, TEntryPoint>
    where TFactory : TestWebApplicationFactory<TEntryPoint>, new()
    where TEntryPoint : class
    where TSchema : IDatabaseSchema, new()
{
    [ClassDataSource<DatabasePool>(Shared = SharedType.PerTestSession)]
    public required DatabasePool Databases { get; init; }

    protected string ConnectionString { get; private set; } = "";

    /// <summary>The name of the connection string that the application reads.</summary>
    protected virtual string ConnectionName => "Default";

    protected override async Task SetupAsync() =>
        ConnectionString = await Databases.RentAsync<TSchema>(
            TestContext.Current!.Execution.CancellationToken
        );

    protected override void ConfigureWebHostBuilder(IWebHostBuilder builder) =>
        builder.UseSetting($"ConnectionStrings:{ConnectionName}", ConnectionString);

    [After(Test)]
    public async Task ReturnDatabaseAsync()
    {
        // The application must not use the database of the next test.
        await DisposeFactoryAsync();
        if (ConnectionString.Length > 0)
        {
            Databases.Return<TSchema>(ConnectionString);
        }
    }
}
