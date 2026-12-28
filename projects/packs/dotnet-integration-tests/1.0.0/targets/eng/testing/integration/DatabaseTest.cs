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
        ConnectionString = await Databases.RentAsync<TSchema>(cancellationToken);

    [After(Test)]
    public void ReturnDatabase()
    {
        if (ConnectionString.Length > 0)
        {
            Databases.Return<TSchema>(ConnectionString);
        }
    }
}
