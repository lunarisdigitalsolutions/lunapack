namespace Lunapack.Cli.Application.Diagnostics;

internal enum SourcePhase
{
    ResolveGitRef,
    FetchGitContent,
    ListGitFiles,
    CheckoutGitContent,
    ValidateGitContent,
    ListOciRepositories,
    ListOciTags,
    ReadOciManifest,
    DownloadOciContent,
    ValidateOciContent,
    PrepareOciPublication,
    CheckOciPublication,
    UploadOciPublication,
    VerifyOciPublication,
}
