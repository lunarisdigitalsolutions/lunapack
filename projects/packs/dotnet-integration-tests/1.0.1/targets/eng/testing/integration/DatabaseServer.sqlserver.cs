using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Respawn;
using Testcontainers.MsSql;
using TUnit.Core.Interfaces;

namespace IntegrationTesting;

/// <summary>The one database container of a test run.</summary>
public sealed class DatabaseServer : IAsyncInitializer, IAsyncDisposable
{
    private readonly MsSqlContainer _container = new MsSqlBuilder(
        Environment.GetEnvironmentVariable("TEST_DATABASE_IMAGE")
            ?? "mcr.microsoft.com/mssql/server:2022-CU27-ubuntu-22.04"
    ).Build();

    public static IDbAdapter Adapter => DbAdapter.SqlServer;

    public static DbConnection Connect(string connectionString) =>
        new SqlConnection(connectionString);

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
        return new SqlConnectionStringBuilder(server) { InitialCatalog = name }.ConnectionString;
    }
}
