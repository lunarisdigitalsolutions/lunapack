#Requires -PSEdition Core

[CmdletBinding()]
param(
    [string]$FixtureDirectory = (Join-Path ([System.IO.Path]::GetTempPath()) "luna-oci-registry-$([guid]::NewGuid().ToString('N'))"),
    [ValidateRange(5, 300)]
    [int]$ReadinessTimeoutSeconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$zotVersion = 'v2.1.23'
$zotBaseUrl = "https://github.com/project-zot/zot/releases/download/$zotVersion"
$zotChecksums = @{
    'zot-darwin-amd64-minimal'     = 'df64d223eb042e8bf352f77e3e49e48e8106c3f70f9d78b0d17331ee09bb1920'
    'zot-darwin-arm64-minimal'     = 'e352d2a6f3a9cf35bbc473f9fd3ded9431d09eb0367a1d1cedef221080d5e3c2'
    'zot-linux-amd64-minimal'      = '8a6e77686bc0e7751766c49828cff6c66b115c854d350c9d936b855463f6c973'
    'zot-linux-arm64-minimal'      = '931d687899cc4b1fcad4c026d2792df6132e6de1b2f329aa730dccee14ec0395'
    'zot-windows-amd64-minimal.exe' = 'd8b29c9cd9d68f46a338a2ae0533991415148587703ec3bd0f909c22604f7bed'
    'zot-windows-arm64-minimal.exe' = '0bcbf5e7641ae250a0adac93cc1da002e87e219890ea6fbb4ea9d838b1c56296'
}
$fixturePath = [System.IO.Path]::GetFullPath($FixtureDirectory)
$statePath = Join-Path $fixturePath 'fixture-state.json'
$started = $false

function Restore-EnvironmentValue {
    param(
        [Parameter(Mandatory)]
        [string]$Name,
        [AllowNull()]
        [string]$Value
    )

    if ($null -eq $Value) {
        Remove-Item -LiteralPath "Env:$Name" -ErrorAction SilentlyContinue
    }
    else {
        Set-Item -LiteralPath "Env:$Name" -Value $Value
    }
}

function Get-ZotAssetName {
    $platform = if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows
    )) {
        'windows'
    }
    elseif ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Linux
    )) {
        'linux'
    }
    elseif ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::OSX
    )) {
        'darwin'
    }
    else {
        throw "Unsupported operating system for the pinned Zot registry fixture: $([System.Environment]::OSVersion)."
    }

    $architecture = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
        ([System.Runtime.InteropServices.Architecture]::X64) { 'amd64' }
        ([System.Runtime.InteropServices.Architecture]::Arm64) { 'arm64' }
        default {
            throw "Unsupported architecture for the pinned Zot registry fixture: $([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture)."
        }
    }

    $extension = if ($platform -eq 'windows') { '.exe' } else { '' }
    return "zot-$platform-$architecture-minimal$extension"
}

function Install-ZotRegistry {
    param(
        [Parameter(Mandatory)]
        [string]$FixturePath
    )

    $assetName = Get-ZotAssetName
    $expectedChecksum = $zotChecksums[$assetName]
    if ([string]::IsNullOrWhiteSpace($expectedChecksum)) {
        throw "No checksum is pinned for Zot registry asset '$assetName'."
    }

    $binaryDirectory = Join-Path $FixturePath 'bin'
    New-Item -ItemType Directory -Force -Path $binaryDirectory | Out-Null
    $binaryPath = Join-Path $binaryDirectory $assetName
    $downloadPath = "$binaryPath.download"
    $previousProgressPreference = $ProgressPreference
    try {
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest `
            -Uri "$zotBaseUrl/$assetName" `
            -OutFile $downloadPath `
            -Headers @{ 'User-Agent' = 'LunaPack-CLI-sanity' } `
            -MaximumRetryCount 3 `
            -RetryIntervalSec 2
        $actualChecksum = (Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash
        if (-not [string]::Equals(
            $actualChecksum,
            $expectedChecksum,
            [System.StringComparison]::OrdinalIgnoreCase
        )) {
            throw "Checksum mismatch for pinned Zot registry asset '$assetName'. Expected $expectedChecksum, got $actualChecksum."
        }
        Move-Item -LiteralPath $downloadPath -Destination $binaryPath
    }
    catch {
        Remove-Item -LiteralPath $downloadPath -Force -ErrorAction SilentlyContinue
        throw
    }
    finally {
        $ProgressPreference = $previousProgressPreference
    }

    if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows
    )) {
        [System.IO.File]::SetUnixFileMode(
            $binaryPath,
            [System.IO.UnixFileMode]::UserRead -bor
                [System.IO.UnixFileMode]::UserWrite -bor
                [System.IO.UnixFileMode]::UserExecute
        )
    }
    return $binaryPath
}

function Get-AvailableLoopbackPort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    try {
        $listener.Start()
        return ([System.Net.IPEndPoint]$listener.LocalEndpoint).Port
    }
    finally {
        $listener.Stop()
    }
}

function New-RegistryProcess {
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)]
        [string]$RegistryExecutable,
        [Parameter(Mandatory)]
        [string]$ConfigPath,
        [Parameter(Mandatory)]
        [string]$WorkingDirectory,
        [Parameter(Mandatory)]
        [string]$ProcessIdentity,
        [Parameter(Mandatory)]
        [string]$StdoutPath,
        [Parameter(Mandatory)]
        [string]$StderrPath
    )

    if (-not $PSCmdlet.ShouldProcess($RegistryExecutable, 'Start local OCI registry fixture')) {
        return
    }

    if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows
    )) {
        return Start-Process `
            -FilePath $RegistryExecutable `
            -ArgumentList @('serve', "`"$ConfigPath`"") `
            -WorkingDirectory $WorkingDirectory `
            -RedirectStandardOutput $StdoutPath `
            -RedirectStandardError $StderrPath `
            -PassThru
    }

    $shell = Get-Command 'sh' -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $shell) {
        throw 'A POSIX shell is required to launch the local OCI registry fixture.'
    }

    $previousEnvironment = @{
        LUNAPACK_OCI_FIXTURE_BINARY   = $env:LUNAPACK_OCI_FIXTURE_BINARY
        LUNAPACK_OCI_FIXTURE_CONFIG   = $env:LUNAPACK_OCI_FIXTURE_CONFIG
        LUNAPACK_OCI_FIXTURE_IDENTITY = $env:LUNAPACK_OCI_FIXTURE_IDENTITY
        LUNAPACK_OCI_FIXTURE_STDERR   = $env:LUNAPACK_OCI_FIXTURE_STDERR
        LUNAPACK_OCI_FIXTURE_STDOUT   = $env:LUNAPACK_OCI_FIXTURE_STDOUT
        LUNAPACK_OCI_FIXTURE_WORKDIR  = $env:LUNAPACK_OCI_FIXTURE_WORKDIR
    }
    try {
        $env:LUNAPACK_OCI_FIXTURE_BINARY = $RegistryExecutable
        $env:LUNAPACK_OCI_FIXTURE_CONFIG = $ConfigPath
        $env:LUNAPACK_OCI_FIXTURE_IDENTITY = $ProcessIdentity
        $env:LUNAPACK_OCI_FIXTURE_STDERR = $StderrPath
        $env:LUNAPACK_OCI_FIXTURE_STDOUT = $StdoutPath
        $env:LUNAPACK_OCI_FIXTURE_WORKDIR = $WorkingDirectory
        # Background only nohup. A shell waiting on a backgrounded "cd && nohup"
        # list can retain the PID pipe until the registry exits (macOS /bin/sh).
        $command = 'cd "$LUNAPACK_OCI_FIXTURE_WORKDIR" || exit 1; ' +
            'nohup "$LUNAPACK_OCI_FIXTURE_BINARY" serve ' +
            '"$LUNAPACK_OCI_FIXTURE_CONFIG" </dev/null ' +
            '>>"$LUNAPACK_OCI_FIXTURE_STDOUT" ' +
            '2>>"$LUNAPACK_OCI_FIXTURE_STDERR" & printf ''%s\n'' "$!"'
        $pidOutput = @(& $shell.Source '-c' $command)
        if ($LASTEXITCODE -ne 0 -or $pidOutput.Count -ne 1) {
            throw 'Unable to launch the detached local OCI registry fixture.'
        }
        $processId = [int]([string]$pidOutput[0]).Trim()
        $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
        if ($null -eq $process) {
            throw "Local OCI registry process $processId exited during startup."
        }
        return $process
    }
    finally {
        foreach ($name in $previousEnvironment.Keys) {
            Restore-EnvironmentValue -Name $name -Value $previousEnvironment[$name]
        }
    }
}

function New-LocalTlsCertificate {
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)]
        [string]$FixturePath
    )

    if (-not $PSCmdlet.ShouldProcess($FixturePath, 'Create generated localhost TLS certificate')) {
        return
    }

    $certificateDirectory = Join-Path $FixturePath 'tls'
    New-Item -ItemType Directory -Force -Path $certificateDirectory | Out-Null
    $rootPath = Join-Path $certificateDirectory 'fixture-root.pem'
    $serverPath = Join-Path $certificateDirectory 'localhost.pem'
    $keyPath = Join-Path $certificateDirectory 'localhost-key.pem'
    $notBefore = [DateTimeOffset]::UtcNow.AddMinutes(-5)
    $notAfter = [DateTimeOffset]::UtcNow.AddDays(1)

    $rootKey = [System.Security.Cryptography.RSA]::Create(2048)
    $leafKey = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $rootRequest = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            'CN=Luna OCI local fixture root',
            $rootKey,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1
        )
        $rootRequest.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new(
                $true,
                $false,
                0,
                $true
            )
        )
        $rootRequest.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
                ([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyCertSign -bor
                    [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::CrlSign),
                $true
            )
        )
        $rootRequest.CertificateExtensions.Add(
            [System.Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension]::new(
                $rootRequest.PublicKey,
                $false
            )
        )
        $rootCertificate = $rootRequest.CreateSelfSigned($notBefore, $notAfter)
        try {
            $leafRequest = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
                'CN=localhost',
                $leafKey,
                [System.Security.Cryptography.HashAlgorithmName]::SHA256,
                [System.Security.Cryptography.RSASignaturePadding]::Pkcs1
            )
            $leafRequest.CertificateExtensions.Add(
                [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new(
                    $false,
                    $false,
                    0,
                    $true
                )
            )
            $leafRequest.CertificateExtensions.Add(
                [System.Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new(
                    ([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor
                        [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment),
                    $true
                )
            )
            $serverAuth = [System.Security.Cryptography.OidCollection]::new()
            $null = $serverAuth.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
            $leafRequest.CertificateExtensions.Add(
                [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new(
                    $serverAuth,
                    $true
                )
            )
            $subjectNames = [System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
            $subjectNames.AddDnsName('localhost')
            $subjectNames.AddIpAddress([System.Net.IPAddress]::Loopback)
            $subjectNames.AddIpAddress([System.Net.IPAddress]::IPv6Loopback)
            $leafRequest.CertificateExtensions.Add($subjectNames.Build())
            $serial = [byte[]]::new(16)
            [System.Security.Cryptography.RandomNumberGenerator]::Fill($serial)
            $issuedCertificate = $leafRequest.Create(
                $rootCertificate,
                $notBefore,
                $notAfter,
                $serial
            )
            $serverCertificate = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::CopyWithPrivateKey(
                $issuedCertificate,
                $leafKey
            )
            try {
                $utf8 = [System.Text.UTF8Encoding]::new($false)
                [System.IO.File]::WriteAllText(
                    $rootPath,
                    $rootCertificate.ExportCertificatePem(),
                    $utf8
                )
                [System.IO.File]::WriteAllText(
                    $serverPath,
                    $serverCertificate.ExportCertificatePem(),
                    $utf8
                )
                [System.IO.File]::WriteAllText(
                    $keyPath,
                    $leafKey.ExportPkcs8PrivateKeyPem(),
                    $utf8
                )
                if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
                    [System.Runtime.InteropServices.OSPlatform]::Windows
                )) {
                    [System.IO.File]::SetUnixFileMode(
                        $keyPath,
                        [System.IO.UnixFileMode]::UserRead -bor [System.IO.UnixFileMode]::UserWrite
                    )
                }
            }
            finally {
                $serverCertificate.Dispose()
                $issuedCertificate.Dispose()
            }
        }
        finally {
            $rootCertificate.Dispose()
        }
    }
    finally {
        $leafKey.Dispose()
        $rootKey.Dispose()
    }

    return [pscustomobject]@{
        CaCertificatePath = $rootPath
        CertificatePath   = $serverPath
        PrivateKeyPath    = $keyPath
    }
}

function Test-RegistryReadiness {
    param(
        [Parameter(Mandatory)]
        [uri]$RegistryUrl,
        [Parameter(Mandatory)]
        [string]$CaCertificatePath,
        [Parameter(Mandatory)]
        [System.Diagnostics.Process]$Process,
        [Parameter(Mandatory)]
        [int]$TimeoutSeconds
    )

    $tlsValidatorTypeName = 'Lunapack.CliSanity.LocalOciRegistryTlsValidator'
    if ($null -eq ($tlsValidatorTypeName -as [type])) {
        Add-Type -TypeDefinition @'
#nullable enable
using System;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Lunapack.CliSanity;

public static class LocalOciRegistryTlsValidator
{
    private static byte[] _customRoot = Array.Empty<byte>();

    public static void Configure(string path)
    {
#pragma warning disable SYSLIB0057
        using var certificate = new X509Certificate2(path);
        _customRoot = certificate.Export(X509ContentType.Cert);
    }

    public static bool Validate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors policyErrors
    )
    {
        const SslPolicyErrors unacceptable =
            SslPolicyErrors.RemoteCertificateNameMismatch
            | SslPolicyErrors.RemoteCertificateNotAvailable;
        if (certificate is null || (policyErrors & unacceptable) != SslPolicyErrors.None)
        {
            return false;
        }

        var existingLeaf = certificate as X509Certificate2;
        using var ownedLeaf = existingLeaf is null
            ? new X509Certificate2(certificate.GetRawCertData())
            : null;
        var leaf = existingLeaf ?? ownedLeaf!;
        using var root = new X509Certificate2(_customRoot);
        using var customChain = new X509Chain();
        customChain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        customChain.ChainPolicy.CustomTrustStore.Add(root);
        customChain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        customChain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
        customChain.ChainPolicy.DisableCertificateDownloads = true;
        return customChain.Build(leaf);
    }
}
'@ | Out-Null
    }
    ($tlsValidatorTypeName -as [type])::Configure($CaCertificatePath)
    $callback = [System.Delegate]::CreateDelegate(
        [System.Net.Security.RemoteCertificateValidationCallback],
        ($tlsValidatorTypeName -as [type]).GetMethod('Validate')
    )
    $handler = [System.Net.Http.SocketsHttpHandler]::new()
    $handler.AllowAutoRedirect = $false
    $handler.SslOptions.CertificateRevocationCheckMode =
        [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
    $handler.SslOptions.RemoteCertificateValidationCallback = $callback
    $client = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(5)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastError = 'registry did not respond before the readiness deadline'
    try {
        while ([DateTime]::UtcNow -lt $deadline) {
            if ($Process.HasExited) {
                throw "Local OCI registry exited with code $($Process.ExitCode) before readiness."
            }

            try {
                $response = $client.GetAsync([uri]::new($RegistryUrl, 'v2/')).GetAwaiter().GetResult()
                try {
                    if ([int]$response.StatusCode -eq 200) {
                        $apiVersion = ($response.Headers.GetValues('Docker-Distribution-Api-Version') |
                            Select-Object -First 1)
                        if ($apiVersion -ne 'registry/2.0') {
                            throw "Registry readiness endpoint returned unexpected Distribution API version '$apiVersion'."
                        }

                        $manifestRequest = [System.Net.Http.HttpRequestMessage]::new(
                            [System.Net.Http.HttpMethod]::Get,
                            [uri]::new($RegistryUrl, 'v2/lunapack-readiness/manifests/not-found')
                        )
                        try {
                            $null = $manifestRequest.Headers.Accept.ParseAdd(
                                'application/vnd.oci.image.manifest.v1+json'
                            )
                            $manifestResponse = $client.SendAsync($manifestRequest).GetAwaiter().GetResult()
                            try {
                                if ([int]$manifestResponse.StatusCode -ne 404) {
                                    throw "Registry manifest readiness endpoint returned HTTP $([int]$manifestResponse.StatusCode)."
                                }
                                return
                            }
                            finally {
                                $manifestResponse.Dispose()
                            }
                        }
                        finally {
                            $manifestRequest.Dispose()
                        }
                    }
                    $lastError = "registry returned HTTP $([int]$response.StatusCode)"
                }
                finally {
                    $response.Dispose()
                }
            }
            catch {
                $lastError = $_.Exception.Message
            }
            [System.Threading.Thread]::Sleep(250)
        }
        throw "Local OCI registry was not ready within ${TimeoutSeconds}s: $lastError."
    }
    finally {
        $client.Dispose()
    }
}

try {
    if (Test-Path -LiteralPath $fixturePath) {
        throw "OCI registry fixture directory already exists: $fixturePath"
    }

    New-Item -ItemType Directory -Force -Path $fixturePath | Out-Null
    if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows
    )) {
        [System.IO.File]::SetUnixFileMode(
            $fixturePath,
            [System.IO.UnixFileMode]::UserRead -bor
                [System.IO.UnixFileMode]::UserWrite -bor
                [System.IO.UnixFileMode]::UserExecute
        )
    }
    $registryExecutable = Install-ZotRegistry -FixturePath $fixturePath
    $tls = New-LocalTlsCertificate -FixturePath $fixturePath
    $port = Get-AvailableLoopbackPort
    $registryUrl = "https://127.0.0.1:$port"
    $storagePath = Join-Path $fixturePath 'registry-data'
    New-Item -ItemType Directory -Force -Path $storagePath | Out-Null
    $configPath = Join-Path $fixturePath 'config.json'
    $config = [ordered]@{
        distSpecVersion = '1.1.0'
        storage = [ordered]@{
            rootDirectory = $storagePath
        }
        http = [ordered]@{
            address = '127.0.0.1'
            port = $port.ToString([System.Globalization.CultureInfo]::InvariantCulture)
            tls = [ordered]@{
                cert = $tls.CertificatePath
                key = $tls.PrivateKeyPath
            }
        }
        log = [ordered]@{
            level = 'info'
        }
    }
    $configJson = $config | ConvertTo-Json -Depth 4
    [System.IO.File]::WriteAllText(
        $configPath,
        $configJson,
        [System.Text.UTF8Encoding]::new($false)
    )
    $stdoutPath = Join-Path $fixturePath 'registry-stdout.log'
    $stderrPath = Join-Path $fixturePath 'registry-stderr.log'
    $processIdentity = [guid]::NewGuid().ToString('N')
    $registryProcess = New-RegistryProcess `
        -RegistryExecutable $registryExecutable `
        -ConfigPath $configPath `
        -WorkingDirectory $fixturePath `
        -ProcessIdentity $processIdentity `
        -StdoutPath $stdoutPath `
        -StderrPath $stderrPath
    $started = $true
    $processStartTimeUtcTicks = if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows
    )) {
        $registryProcess.StartTime.ToUniversalTime().Ticks
    }
    else {
        0
    }
    $state = [pscustomobject]@{
        FixtureMarker            = 'lunapack-local-oci-registry-v1'
        FixtureDirectory         = $fixturePath
        RegistryBinaryPath       = $registryExecutable
        RegistryUrl              = $registryUrl
        CaCertificatePath        = $tls.CaCertificatePath
        ProcessId                = $registryProcess.Id
        ProcessIdentity          = $processIdentity
        ProcessStartTimeUtcTicks = $processStartTimeUtcTicks
    }
    $state | ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding utf8NoBOM

    Test-RegistryReadiness `
        -RegistryUrl $registryUrl `
        -CaCertificatePath $tls.CaCertificatePath `
        -Process $registryProcess `
        -TimeoutSeconds $ReadinessTimeoutSeconds

    # Reacquire the process after releasing the launch handle. This verifies that the
    # registry did not depend on PowerShell-owned redirection pipes surviving the script.
    $registryProcess.Dispose()
    $registryProcess = Get-Process -Id ([int]$state.ProcessId) -ErrorAction Stop
    Test-RegistryReadiness `
        -RegistryUrl $registryUrl `
        -CaCertificatePath $tls.CaCertificatePath `
        -Process $registryProcess `
        -TimeoutSeconds $ReadinessTimeoutSeconds

    [pscustomobject]@{
        RegistryUrl       = $registryUrl
        CaCertificatePath = $tls.CaCertificatePath
        StateDirectory    = $fixturePath
        ProcessId         = $registryProcess.Id
    }
}
catch {
    foreach ($logPath in @(
        (Join-Path $fixturePath 'registry-stdout.log'),
        (Join-Path $fixturePath 'registry-stderr.log')
    )) {
        if (Test-Path -LiteralPath $logPath -PathType Leaf) {
            $log = Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue
            if (-not [string]::IsNullOrWhiteSpace($log)) {
                Write-Warning "$([System.IO.Path]::GetFileName($logPath)):$([Environment]::NewLine)$log"
            }
        }
    }
    if (Test-Path -LiteralPath $statePath) {
        try {
            & (Join-Path $PSScriptRoot 'Stop-LocalOciRegistry.ps1') -StateDirectory $fixturePath
        }
        catch {
            Write-Warning "Unable to clean failed OCI registry fixture: $($_.Exception.Message)"
            $trackedProcess = Get-Variable -Name registryProcess -ValueOnly -ErrorAction SilentlyContinue
            if ($null -ne $trackedProcess -and -not $trackedProcess.HasExited) {
                try {
                    $trackedProcess.Kill($true)
                    $trackedProcess.WaitForExit(10000) | Out-Null
                }
                catch {
                    Write-Warning "Unable to stop failed registry process: $($_.Exception.Message)"
                }
            }
        }
    }
    elseif (Test-Path -LiteralPath $fixturePath) {
        $untrackedProcess = Get-Variable -Name registryProcess -ValueOnly -ErrorAction SilentlyContinue
        if ($null -ne $untrackedProcess -and -not $untrackedProcess.HasExited) {
            try {
                $untrackedProcess.Kill($true)
                $untrackedProcess.WaitForExit(10000) | Out-Null
            }
            catch {
                Write-Warning "Unable to stop untracked registry process: $($_.Exception.Message)"
            }
        }
        Remove-Item -LiteralPath $fixturePath -Recurse -Force -ErrorAction SilentlyContinue
    }
    throw
}
finally {
    if ($started -and $null -ne (Get-Variable -Name registryProcess -ErrorAction SilentlyContinue)) {
        $registryProcess.Dispose()
    }
}
