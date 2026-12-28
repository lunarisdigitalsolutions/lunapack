param($Context)

dotnet tool restore --tool-manifest dotnet-tools.json
if ($LASTEXITCODE -ne 0) { throw 'Could not restore local .NET tools.' }
