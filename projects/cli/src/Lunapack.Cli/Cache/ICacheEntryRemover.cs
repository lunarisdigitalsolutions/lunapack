using Lunapack.Cli.Application.CommandExecution;

namespace Lunapack.Cli.Cache;

internal interface ICacheEntryRemover
{
    ManifestOperationResult<bool> Remove(CacheLocation location, string path);
}
