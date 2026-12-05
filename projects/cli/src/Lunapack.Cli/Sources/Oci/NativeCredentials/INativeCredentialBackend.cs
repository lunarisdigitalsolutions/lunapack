namespace Lunapack.Cli.Sources.Oci.NativeCredentials;

internal interface INativeCredentialBackend
{
    byte[]? Get(string identity);

    void Remove(string identity);

    void Save(string identity, byte[] payload);
}
