using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IntegrationTesting;

/// <summary>Sets up a new, empty test database, for example with the migrations.</summary>
public interface IDatabaseSchema
{
    /// <summary>Tables whose rows stay when a database is reset.</summary>
    IReadOnlyCollection<string> TablesToKeep => ["__EFMigrationsHistory"];

    Task CreateAsync(string connectionString, CancellationToken cancellationToken);
}
