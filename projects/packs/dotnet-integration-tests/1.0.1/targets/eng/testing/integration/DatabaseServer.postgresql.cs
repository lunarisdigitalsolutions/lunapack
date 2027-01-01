using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Respawn;
using Testcontainers.PostgreSql;
using TUnit.Core.Interfaces;

namespace IntegrationTesting;

/// <summary>The one database container of a test run.</summary>
public sealed class DatabaseServer : IAsyncInitializer, IAsyncDisposable
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        Environment.GetEnvironmentVariable("TEST_DATABASE_IMAGE") ?? "postgres:17.12-alpine"
    ).Build();

    public static IDbAdapter Adapter => DbAdapter.Postgres;

    public static DbConnection Connect(string connectionString) =>
        new NpgsqlConnection(connectionString);

    public Task InitializeAsync() => _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public async Task<string> CreateDatabaseAsync(int number, CancellationToken cancellationToken)
    {
        var name = $"test_{number}";
        var server = _container.GetConnectionString();
        await using var connection = Connect(server);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {name}";
        await command.ExecuteNonQueryAsync(cancellationToken);
        return new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
    }
}
