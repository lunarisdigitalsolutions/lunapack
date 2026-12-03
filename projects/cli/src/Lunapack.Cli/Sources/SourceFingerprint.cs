namespace Lunapack.Cli.Sources;

internal sealed record SourceFingerprint
{
    public const string GitType = "git";

    public const string LocalType = "local";

    public const string OciType = "oci";

    public required string Identity { get; init; }

    public string? Path { get; init; }

    public string? Ref { get; init; }

    public required string Type { get; init; }

    public string Value =>
        ProjectSourceKindMap.TryParse(Type, out var kind)
            ? ProjectSourceIdentityProviders.Default.Get(kind).FormatFingerprint(this)
            : throw new InvalidOperationException("Unsupported configured source type.");

    public override string ToString() => Value;
}
