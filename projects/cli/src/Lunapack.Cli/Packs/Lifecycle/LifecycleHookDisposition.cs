namespace Lunapack.Cli.Packs.Lifecycle;

/// <summary>
/// How a command would handle a planned lifecycle hook.
/// </summary>
internal enum LifecycleHookDisposition
{
    /// <summary>A trust setting denies the script.</summary>
    Blocked,

    /// <summary>The selected script mode skips the script.</summary>
    Skipped,
    Allowed,
    ConfirmationRequired,

    /// <summary>The hook is an instruction, which is displayed and not executed.</summary>
    Shown,

    /// <summary>A pack reference disables the event.</summary>
    Suppressed,
}
