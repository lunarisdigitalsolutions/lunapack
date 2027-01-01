using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Respawn;
using Respawn.Graph;

namespace IntegrationTesting;

/// <summary>
/// The databases of a test run. Each test rents one for itself, so that tests
/// run in parallel. A database that another test used is reset first.
/// </summary>
public sealed class DatabasePool
{
    private readonly ConcurrentDictionary<Type, ConcurrentBag<string>> _free = new();
    private int _count;

    [ClassDataSource<DatabaseServer>(Shared = SharedType.PerTestSession)]
    public required DatabaseServer Server { get; init; }

    public async Task<string> RentAsync<TSchema>(CancellationToken cancellationToken)
        where TSchema : IDatabaseSchema, new()
    {
        var schema = new TSchema();
        if (_free.TryGetValue(typeof(TSchema), out var free) && free.TryTake(out var used))
        {
            await ResetAsync(used, schema, cancellationToken);
            return used;
        }

        var connectionString = await Server.CreateDatabaseAsync(
            Interlocked.Increment(ref _count),
            cancellationToken
        );
        await schema.CreateAsync(connectionString, cancellationToken);
        return connectionString;
    }

    public void Return<TSchema>(string connectionString)
        where TSchema : IDatabaseSchema, new() =>
        _free.GetOrAdd(typeof(TSchema), _ => []).Add(connectionString);

    internal async Task<string> RentForTestAsync<TSchema>(CancellationToken cancellationToken)
        where TSchema : IDatabaseSchema, new()
    {
        var onDispose = TestContext.Current?.Events.OnDispose
            ?? throw new InvalidOperationException("A database lease needs a running TUnit test.");
        var connectionString = await RentAsync<TSchema>(cancellationToken);
        // TUnit disposes the context after the test instance and its async cleanup.
        onDispose.Add(
            (_, _) =>
            {
                Return<TSchema>(connectionString);
                return ValueTask.CompletedTask;
            }
        );
        return connectionString;
    }

    private static async Task ResetAsync(
        string connectionString,
        IDatabaseSchema schema,
        CancellationToken cancellationToken
    )
    {
        await using var connection = DatabaseServer.Connect(connectionString);
        await connection.OpenAsync(cancellationToken);
        var respawner = await Respawner.CreateAsync(
            connection,
            new RespawnerOptions
            {
                DbAdapter = DatabaseServer.Adapter,
                TablesToIgnore = [.. schema.TablesToKeep.Select(name => new Table(name))],
                WithReseed = true,
            }
        );
        await respawner.ResetAsync(connection);
    }
}
