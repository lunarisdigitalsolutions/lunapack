using TUnit.Core.Interfaces;

[assembly: ParallelLimiter<Lunapack.Cli.IntegrationTests.ProcessTestLimit>]

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Limits how many process tests run at the same time.
/// </summary>
/// <remarks>
/// Every test starts CLI processes, which start Git processes. The default of four tests for each
/// core ran more than 130 processes on 16 cores, so a single command could exceed its time limit.
/// </remarks>
public sealed class ProcessTestLimit : IParallelLimit
{
    public int Limit => Environment.ProcessorCount;
}
