param($Context)

$paths = @('src', 'tests')
if ($null -ne $Context.Files) {
    $paths = @($Context.Files -match '^(src|tests)/.*\.(cs|csproj)$')
}
if ($paths.Count) { dotnet csharpier format @paths }
