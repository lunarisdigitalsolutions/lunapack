using System.Threading;
using System.Threading.Tasks;

namespace IntegrationTesting;

/// <summary>A test with a database of its own.</summary>
public abstract class DatabaseTest<TSchema>
    where TSchema : IDatabaseSchema, new()
{
    [ClassDataSource<DatabasePool>(Shared = SharedType.PerTestSession)]
    public required DatabasePool Databases { get; init; }

    protected string ConnectionString { get; private set; } = "";

    [Before(Test)]
    public async Task RentDatabaseAsync(CancellationToken cancellationToken) =>
        ConnectionString = await Databases.RentForTestAsync<TSchema>(cancellationToken);
}
