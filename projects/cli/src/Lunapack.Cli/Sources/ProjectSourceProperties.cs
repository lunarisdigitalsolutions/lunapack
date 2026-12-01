namespace Lunapack.Cli.Sources;

internal sealed record ProjectSourceProperties(
    string? Path,
    string? Reference,
    int? TimeoutSeconds,
    string? Name,
    string? Type,
    string? Url,
    string? Username
);
