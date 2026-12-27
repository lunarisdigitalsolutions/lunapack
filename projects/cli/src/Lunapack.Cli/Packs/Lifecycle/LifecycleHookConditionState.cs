namespace Lunapack.Cli.Packs.Lifecycle;

internal enum LifecycleHookConditionState
{
    Met,
    NotMet,

    /// <summary>The condition uses the result of an earlier script.</summary>
    RuntimeDependent,
}
