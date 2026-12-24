namespace Lunapack.Cli.Sources.Oci;

internal static class OciPackMediaTypes
{
    public const string Config = "application/vnd.lunapack.pack.config.v1+json";
    public const string ContentZip = "application/vnd.lunapack.pack.content.v1+zip";
    public const string Manifest = "application/vnd.oci.image.manifest.v1+json";
    public const string PackArtifact = "application/vnd.lunapack.pack.v1";
    public const string Empty = "application/vnd.oci.empty.v1+json";
    public const string RedirectArtifact = "application/vnd.lunapack.redirect.v1";
    public const string RedirectConfig = "application/vnd.lunapack.redirect.config.v1+json";
}
