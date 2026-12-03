using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Packs.Authoring.Commands;

internal static class PackHookAuthoringRules
{
    public static string[] Names { get; } =
    ["preInstall", "postInstall", "preUpdate", "postUpdate", "preUninstall", "postUninstall"];

    public static List<PackManifest.PackHook>? Get(PackManifest.PackHooks hooks, string hook) =>
        hook switch
        {
            "preInstall" => hooks.PreInstall,
            "postInstall" => hooks.PostInstall,
            "postUninstall" => hooks.PostUninstall,
            "preUpdate" => hooks.PreUpdate,
            "postUpdate" => hooks.PostUpdate,
            "preUninstall" => hooks.PreUninstall,
            _ => null,
        };

    public static bool IsSupported(string? hook) => Names.Contains(hook, StringComparer.Ordinal);

    public static string? Remove(PackManifest manifest, string hook, int position)
    {
        if (manifest.Hooks is not { } hooks)
        {
            return $"Lifecycle hook position '{position}' does not exist in '{hook}'.";
        }

        var declarations = Get(hooks, hook);
        if (position <= 0 || declarations is null || position > declarations.Count)
        {
            return $"Lifecycle hook position '{position}' does not exist in '{hook}'.";
        }

        declarations.RemoveAt(position - 1);
        if (declarations.Count == 0)
        {
            Set(hooks, hook, null);
        }

        return null;
    }

    public static void Set(
        PackManifest.PackHooks hooks,
        string hook,
        List<PackManifest.PackHook>? declarations
    )
    {
        switch (hook)
        {
            case "preInstall":
                hooks.PreInstall = declarations;
                break;
            case "postInstall":
                hooks.PostInstall = declarations;
                break;
            case "postUninstall":
                hooks.PostUninstall = declarations;
                break;
            case "preUpdate":
                hooks.PreUpdate = declarations;
                break;
            case "postUpdate":
                hooks.PostUpdate = declarations;
                break;
            case "preUninstall":
                hooks.PreUninstall = declarations;
                break;
        }
    }
}
