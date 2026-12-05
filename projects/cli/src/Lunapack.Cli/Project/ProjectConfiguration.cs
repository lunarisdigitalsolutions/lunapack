using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Project;

internal sealed record ProjectConfiguration
{
    public Dictionary<string, Link> Links { get; set; } = new(StringComparer.Ordinal);

    public List<RequestedPack> Packs { get; set; } = [];

    public CliPreferences? Preferences { get; set; }

    public ProjectPolicy? Policy { get; set; }

    public Remapping? Remap { get; set; }

    public int SchemaVersion { get; set; }

    public List<Source> Sources { get; set; } = [];

    public ProjectTrust Trust { get; set; } = new();

    public Dictionary<string, object> Variables { get; set; } = new(StringComparer.Ordinal);

    internal record Source
    {
        internal virtual ProjectSourceKind Kind => ProjectSourceKind.Unknown;

        public required string Name { get; set; }
    }

    internal sealed record Link
    {
        public List<string> Excludes { get; set; } = [];

        public bool? Flatten { get; set; }

        public List<string> Includes { get; set; } = [];

        public string? Path { get; set; }

        public string? Ref { get; set; }

        public required string Source { get; set; }

        public string? StripPrefix { get; set; }

        public string? Target { get; set; }
    }

    internal sealed record GitSource : Source
    {
        internal override ProjectSourceKind Kind => ProjectSourceKind.Git;

        public string? Path { get; set; }

        public string? Ref { get; set; }

        public int? TimeoutSeconds { get; set; }

        public string Type { get; set; } = "git";

        public required string Url { get; set; }
    }

    internal sealed record LocalSource : Source
    {
        internal override ProjectSourceKind Kind => ProjectSourceKind.Local;

        public required string Path { get; set; }

        public string Type { get; set; } = "local";
    }

    internal sealed record OciSource : Source
    {
        internal override ProjectSourceKind Kind => ProjectSourceKind.Oci;

        public string? Path { get; set; }

        public string Type { get; set; } = "oci";

        public string? Username { get; set; }

        public required string Url { get; set; }
    }

    internal sealed record Remapping
    {
        public Dictionary<string, string> Directories { get; set; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed record ProjectTrust
    {
        public ScriptDenial? Deny { get; set; }

        public List<TrustedPack> Packs { get; set; } = [];

        public LifecycleHookPolicy? Scripts { get; set; }

        public List<string> Sources { get; set; } = [];
    }

    internal sealed record RequestedPack
    {
        public string? Destination { get; set; }

        public required string Id { get; set; }

        public Remapping? Remap { get; set; }

        public string? Version { get; set; }
    }

    internal sealed record TrustedPack
    {
        public required string Id { get; set; }

        public required string Source { get; set; }
    }
}
