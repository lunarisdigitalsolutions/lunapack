#requires -Version 7.0

<#
.SYNOPSIS
  Checks the GitHub Actions workflows of this repository.

.DESCRIPTION
  Runs three checks on the files in .github/workflows and on every action
  file (action.yml or action.yaml) in the repository:

  - "pins": every action that is not part of this repository is pinned to a
    full commit SHA, and every container image of a job, a service, or a
    step to a digest.
  - "actionlint": actionlint finds no error in a workflow.
  - "zizmor": zizmor finds no security problem in a workflow, an action, or
    the Dependabot configuration.

  The first run downloads pinned versions of actionlint and zizmor from their
  official releases into the folder .tools and checks their SHA-256
  checksums. Later runs need no network.

  The script ends with exit code 0 when no check found anything, with 1 when
  a check reported a finding, and with 2 when a check could not run.

.PARAMETER Only
  The checks to run, separated by commas. The default is all three.

.EXAMPLE
  ./eng/github/workflow-hygiene.ps1

.EXAMPLE
  ./eng/github/workflow-hygiene.ps1 -Only pins
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string[]] $Only = @('pins', 'actionlint', 'zizmor')
)

$ErrorActionPreference = 'Stop'

# "pwsh -File" passes "pins,actionlint" as one value, so the names are split
# here.
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$unknown = @($Only | Where-Object { $_ -cnotin 'pins', 'actionlint', 'zizmor' })
if ($Only.Count -eq 0 -or $unknown.Count -gt 0) {
    Write-Host "workflow-hygiene: -Only takes 'pins', 'actionlint' and 'zizmor', and not '$($unknown -join "', '")'."
    exit 2
}

# The releases and the SHA-256 checksums of their archives. The checksums of
# actionlint come from the file actionlint_1.7.12_checksums.txt of its
# release, and those of zizmor from the digests that GitHub lists for the
# files of its release. Change a version and its checksums together.
$actionlintVersion = '1.7.12'
$actionlintChecksums = @{
    'darwin_amd64.tar.gz' = '5b44c3bc2255115c9b69e30efc0fecdf498fdb63c5d58e17084fd5f16324c644'
    'darwin_arm64.tar.gz' = 'aba9ced2dee8d27fecca3dc7feb1a7f9a52caefa1eb46f3271ea66b6e0e6953f'
    'linux_amd64.tar.gz'  = '8aca8db96f1b94770f1b0d72b6dddcb1ebb8123cb3712530b08cc387b349a3d8'
    'linux_arm64.tar.gz'  = '325e971b6ba9bfa504672e29be93c24981eeb1c07576d730e9f7c8805afff0c6'
    'windows_amd64.zip'   = '6e7241b51e6817ea6a047693d8e6fed13b31819c9a0dd6c5a726e1592d22f6e9'
    'windows_arm64.zip'   = 'cadcf7ea4efe3a68728893813643cebe1185e5b1d4be5b96245f65c9a4d5ea41'
}
$zizmorVersion = '1.33.1'
$zizmorChecksums = @{
    'aarch64-apple-darwin.tar.gz'      = '68516d45723aac36e9c87c47d56e8418009fcb919c6ceb44514d85b9d0c1c011'
    'aarch64-unknown-linux-gnu.tar.gz' = 'aa487c792a7cbbe86e4f8dccd3b66de33b3b51813c090aaa0842d7ea08a3fc35'
    'x86_64-apple-darwin.tar.gz'       = '8b609d38243c6dd6ddd29bf93d02d886eb507383fe4735b1cde73e66e4de4f29'
    'x86_64-pc-windows-msvc.zip'       = 'f02ebeedf651da468b4de19d31f0609050af74e11be41dc46d82e355cf44f68b'
    'x86_64-unknown-linux-gnu.tar.gz'  = '3e6a301c7a820a2501915f5a9de8c0486da82bdec7965f068477538a98743d43'
}

# Exit code for a check that could not run, as opposed to a finding.
$runError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path

# Folders that hold no workflow or action file of this repository.
$skippedFolders = '.git', '.tools', 'node_modules'

# Returns the workflow files and the action files, relative to the root.
# GitHub reads workflows only from .github/workflows. An action can be in
# any folder, so the whole repository is searched for action files.
function Get-WorkflowFiles {
    $files = [System.Collections.Generic.SortedSet[string]]::new([System.StringComparer]::Ordinal)
    $workflows = Join-Path $root '.github/workflows'
    if (Test-Path -LiteralPath $workflows -PathType Container) {
        Get-ChildItem -LiteralPath $workflows -File -Force |
            Where-Object { $_.Extension -cin '.yml', '.yaml' } |
            ForEach-Object { $null = $files.Add(".github/workflows/$($_.Name)") }
    }
    $folders = [System.Collections.Generic.Stack[string]]::new()
    $folders.Push($root)
    while ($folders.Count -gt 0) {
        $folder = $folders.Pop()
        foreach ($entry in Get-ChildItem -LiteralPath $folder -Force -ErrorAction SilentlyContinue) {
            if ($entry.PSIsContainer) {
                # A link to a folder is not followed.
                if ($entry.Name -cnotin $skippedFolders -and -not $entry.LinkType) {
                    $folders.Push($entry.FullName)
                }
            }
            elseif ($entry.Name -cin 'action.yml', 'action.yaml') {
                $null = $files.Add([System.IO.Path]::GetRelativePath($root, $entry.FullName).Replace('\', '/'))
            }
        }
    }
    return @($files)
}

# Returns a line of YAML without its comment.
function Remove-YamlComment {
    param([string] $Line)

    $quote = [char] 0
    for ($index = 0; $index -lt $Line.Length; $index++) {
        $character = $Line[$index]
        if ($quote -ne [char] 0) {
            if ($character -eq '\' -and $quote -eq '"') {
                $index++
            }
            elseif ($character -eq $quote) {
                $quote = [char] 0
            }
            continue
        }
        $atStart = $index -eq 0 -or " `t{[,:".Contains($Line[$index - 1])
        if (($character -eq '"' -or $character -eq "'") -and $atStart) {
            $quote = $character
        }
        elseif ($character -eq '#' -and ($index -eq 0 -or [char]::IsWhiteSpace($Line[$index - 1]))) {
            return $Line.Substring(0, $index)
        }
    }
    return $Line
}

# Returns how many flow collections ("{" and "[") a text opens, minus how
# many it closes. Brackets inside quotes do not count.
function Get-FlowChange {
    param([string] $Text)

    $change = 0
    $quote = [char] 0
    foreach ($character in $Text.ToCharArray()) {
        if ($quote -ne [char] 0) {
            if ($character -eq $quote) { $quote = [char] 0 }
        }
        elseif ($character -eq '"' -or $character -eq "'") { $quote = $character }
        elseif ($character -eq '{' -or $character -eq '[') { $change++ }
        elseif ($character -eq '}' -or $character -eq ']') { $change-- }
    }
    return $change
}

# Returns what is wrong with one reference, or $null when it is pinned.
# "uses" is the value of a "uses:" key, and "image" is a container image.
function Get-PinProblem {
    param([string] $Kind, [string] $Value)

    $value = $Value.Trim()
    if ($value.Length -ge 2 -and $value[0] -eq $value[-1] -and '"'''.Contains($value[0])) {
        $value = $value.Substring(1, $value.Length - 2)
    }
    # A value on the next line, in a block, or behind an anchor is valid
    # YAML that this check does not read. It asks for the plain form.
    if ($value -eq '' -or $value -cmatch '^[|>&*!]') {
        return "'$Kind' has no plain value on the same line. Write the pinned reference directly behind '${Kind}:'."
    }
    if ($Kind -ceq 'image') {
        # The value of an expression is not known here.
        if ($value.Contains('${{')) {
            return $null
        }
        if ($value -cnotmatch '@sha256:[0-9a-f]{64}$') {
            return "'$value' is not pinned to a digest. Use <image>@sha256:<digest>."
        }
        return $null
    }
    # An action or a workflow of this repository changes only with a commit
    # to this repository.
    if ($value -cmatch '^\.\.?/') {
        return $null
    }
    if ($value -cmatch '^docker://') {
        if ($value -cnotmatch '@sha256:[0-9a-f]{64}$') {
            return "'$value' is not pinned to a digest. Use docker://<image>@sha256:<digest>."
        }
        return $null
    }
    if ($value -cnotmatch '^[^@\s]+@[0-9a-f]{40}$') {
        return "'$value' is not pinned to a full commit SHA. Use <owner>/<repository>@<40 hexadecimal digits> and add the version as a comment."
    }
    return $null
}

# Reports every "uses:" and every container image that can change without a
# change to this repository. Returns the number of findings.
#
# PowerShell has no YAML parser, so this reads the files line by line. It
# knows keys in block style and in flow style ("{ uses: ... }"), keys in
# quotes, comments, and block scalars such as "run: |", whose text it skips.
function Test-Pins {
    param([string[]] $Files)

    # A key in block style: the key, and what follows the colon.
    $keyPattern = '^(?<quote>[''"]?)(?<key>[^\s''":{}\[\],&*!|>%@`#-][^''":]*?)\k<quote>\s*:(?:\s+(?<rest>.*))?$'
    # A key in flow style, at the start of a line or behind "{", "[" or ",".
    $flowPattern = '(?:^\s*|(?<=[{\[,]\s*))(?<quote>[''"]?)(?<key>uses|image|container)\k<quote>\s*:\s*(?<value>"[^"]*"|''[^'']*''|[^\s,}\]]*)'
    # Below these keys, "uses" and "image" are names that a project chose.
    $valueKeys = 'with', 'env', 'secrets', 'inputs', 'outputs', 'vars'

    $findings = 0
    foreach ($file in $Files) {
        $isAction = ($file -split '/')[-1] -cin 'action.yml', 'action.yaml'
        # The keys above the current line, each with its column.
        $stack = [System.Collections.Generic.List[object]]::new()
        $scalarColumn = -1
        $depth = 0
        $number = 0
        foreach ($raw in [System.IO.File]::ReadAllLines((Join-Path $root $file))) {
            $number++
            $indent = $raw.Length - $raw.TrimStart(' ').Length
            if ($scalarColumn -ge 0) {
                # The text of a block scalar is indented more than its key.
                if ($raw.Trim() -eq '' -or $indent -gt $scalarColumn) {
                    continue
                }
                $scalarColumn = -1
            }
            $line = (Remove-YamlComment $raw).TrimEnd()
            if ($line.Trim() -eq '') {
                continue
            }
            # The column of the key or value, behind the dashes of a list.
            $column = ($line -replace '^(\s*(?:-\s+)*).*$', '$1').Length
            $content = $line.Substring($column)
            $problems = [System.Collections.Generic.List[string]]::new()

            $key = $null
            $rest = $content
            $parents = @($stack | ForEach-Object { $_.Key })
            if ($depth -eq 0 -and $content -cmatch $keyPattern) {
                $key = $Matches['key']
                $rest = ([string] $Matches['rest']).Trim()
                while ($stack.Count -gt 0 -and $stack[$stack.Count - 1].Column -ge $column) {
                    $stack.RemoveAt($stack.Count - 1)
                }
                $parents = @($stack | ForEach-Object { $_.Key })
                $stack.Add([pscustomobject]@{ Column = $column; Key = $key })
            }
            if ($rest -cmatch '^[|>][+-]?[0-9]?[+-]?$') {
                $scalarColumn = $null -ne $key ? $column : $indent
            }

            $flowText = if ($depth -gt 0) { $content } elseif ($rest -cmatch '^[{\[]') { $rest } else { '' }
            if ($null -ne $key -and $flowText -eq '') {
                $inJob = $parents.Count -ge 2 -and $parents[0] -ceq 'jobs'
                if ($key -ceq 'uses' -and ($parents.Count -eq 0 -or $parents[-1] -cnotin $valueKeys)) {
                    $problems.Add((Get-PinProblem 'uses' $rest))
                }
                elseif ($key -ceq 'container' -and $inJob -and $parents.Count -eq 2 -and $rest -ne '') {
                    # The short form: "container: <image>".
                    $problems.Add((Get-PinProblem 'image' $rest))
                }
                elseif ($key -ceq 'image') {
                    $ofContainer = $inJob -and $parents.Count -eq 3 -and $parents[2] -ceq 'container'
                    $ofService = $inJob -and $parents.Count -eq 4 -and $parents[2] -ceq 'services'
                    if ($ofContainer -or $ofService) {
                        $problems.Add((Get-PinProblem 'image' $rest))
                    }
                    elseif ($isAction -and $parents.Count -eq 1 -and $parents[0] -ceq 'runs' -and $rest.Trim('''', '"') -cmatch '^docker://') {
                        # An action that runs in a container. A Dockerfile of
                        # this repository needs no pin.
                        $problems.Add((Get-PinProblem 'uses' $rest))
                    }
                }
            }
            if ($flowText -ne '') {
                # In flow style the check does not know the keys between the
                # last key in block style and this one. It reads every
                # "uses", and every image at a place where a job can have a
                # container or a service.
                $context = @($stack | ForEach-Object { $_.Key })
                $inJobs = $context.Count -ge 1 -and $context[0] -ceq 'jobs'
                $imagePlace = $inJobs -and ($context.Count -le 2 -or $context[2] -cin 'container', 'services')
                foreach ($match in [regex]::Matches($flowText, $flowPattern)) {
                    $name = $match.Groups['key'].Value
                    $value = $match.Groups['value'].Value
                    if ($name -ceq 'uses') {
                        $problems.Add((Get-PinProblem 'uses' $value))
                    }
                    elseif ($value -cmatch '^[{\[]') {
                        continue
                    }
                    elseif ($name -ceq 'image' -and $imagePlace) {
                        $problems.Add((Get-PinProblem 'image' $value))
                    }
                    elseif ($name -ceq 'image' -and $isAction -and $value.Trim('''', '"') -cmatch '^docker://') {
                        $problems.Add((Get-PinProblem 'uses' $value))
                    }
                    elseif ($name -ceq 'container' -and $inJobs -and $context.Count -le 2 -and $value -ne '') {
                        $problems.Add((Get-PinProblem 'image' $value))
                    }
                }
                $depth = [Math]::Max(0, $depth + (Get-FlowChange $flowText))
            }

            foreach ($problem in $problems) {
                if ($problem) {
                    $findings++
                    Write-Host "${file}:${number}: $problem"
                }
            }
        }
    }
    return $findings
}
# Returns the path of a program in .tools, and downloads it when it is not
# there yet.
function Get-Tool {
    param(
        [string] $Name,
        [string] $Version,
        [string] $Address,
        [string] $ArchiveName,
        [string] $Checksum
    )

    $folder = Join-Path $root ".tools/$Name/$Version"
    $programName = $IsWindows ? "$Name.exe" : $Name
    $program = Join-Path $folder $programName
    if (Test-Path -LiteralPath $program -PathType Leaf) {
        return $program
    }

    $work = Join-Path $root ".tools/$Name/$Version.$PID.tmp"
    $null = New-Item -ItemType Directory -Path $work -Force
    try {
        $archive = Join-Path $work $ArchiveName
        Write-Host "workflow-hygiene: downloading $Name $Version from $Address"
        try {
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri $Address -OutFile $archive -MaximumRetryCount 2 -RetryIntervalSec 2
        }
        catch {
            throw "the download of $Address failed: $($_.Exception.Message)"
        }
        $actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -cne $Checksum) {
            throw "the SHA-256 checksum of $ArchiveName is $actual, and the pinned checksum is $Checksum. The file was not used."
        }
        if ($ArchiveName.EndsWith('.zip')) {
            Expand-Archive -LiteralPath $archive -DestinationPath $work
        }
        else {
            & tar -xzf $archive -C $work
            if ($LASTEXITCODE -ne 0) {
                throw "'tar' could not unpack $ArchiveName."
            }
        }
        $unpacked = Get-ChildItem -LiteralPath $work -File -Recurse |
            Where-Object { $_.Name -ceq $programName } |
            Select-Object -First 1
        if (-not $unpacked) {
            throw "$ArchiveName does not contain $programName."
        }
        $null = New-Item -ItemType Directory -Path $folder -Force
        Move-Item -LiteralPath $unpacked.FullName -Destination $program -Force
    }
    finally {
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
    return $program
}

function Get-Platform {
    $system = if ($IsWindows) { 'windows' } elseif ($IsMacOS) { 'darwin' } elseif ($IsLinux) { 'linux' } else { '' }
    $architecture = switch ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture) {
        'X64' { 'x64' }
        'Arm64' { 'arm64' }
        default { '' }
    }
    return [pscustomobject]@{ System = $system; Architecture = $architecture }
}

function Get-Actionlint {
    $platform = Get-Platform
    $architecture = $platform.Architecture -eq 'x64' ? 'amd64' : $platform.Architecture
    $key = "$($platform.System)_$architecture.$($IsWindows ? 'zip' : 'tar.gz')"
    if (-not $actionlintChecksums.ContainsKey($key)) {
        throw "actionlint $actionlintVersion has no pinned download for this operating system and processor."
    }
    $archiveName = "actionlint_${actionlintVersion}_$key"
    return Get-Tool -Name 'actionlint' -Version $actionlintVersion -ArchiveName $archiveName -Checksum $actionlintChecksums[$key] `
        -Address "https://github.com/rhysd/actionlint/releases/download/v$actionlintVersion/$archiveName"
}

function Get-Zizmor {
    $platform = Get-Platform
    $architecture = $platform.Architecture -eq 'x64' ? 'x86_64' : 'aarch64'
    $key = switch ($platform.System) {
        'windows' { "$architecture-pc-windows-msvc.zip" }
        'darwin' { "$architecture-apple-darwin.tar.gz" }
        'linux' { "$architecture-unknown-linux-gnu.tar.gz" }
        default { '' }
    }
    if (-not $platform.Architecture -or -not $zizmorChecksums.ContainsKey($key)) {
        throw "zizmor $zizmorVersion has no pinned download for this operating system and processor."
    }
    $archiveName = "zizmor-$key"
    return Get-Tool -Name 'zizmor' -Version $zizmorVersion -ArchiveName $archiveName -Checksum $zizmorChecksums[$key] `
        -Address "https://github.com/zizmorcore/zizmor/releases/download/v$zizmorVersion/$archiveName"
}

# Runs a downloaded program in the root and returns its exit code, or $null
# when the program could not be started.
function Invoke-Tool {
    param([string] $Name, [string] $Program, [string[]] $ToolArguments)

    Push-Location -LiteralPath $root
    try {
        if ((Get-Item -LiteralPath $Program).Length -eq 0) {
            throw 'the file is empty.'
        }
        & $Program @ToolArguments | Out-Host
        return $LASTEXITCODE
    }
    catch {
        Write-Host "workflow-hygiene: the $Name program in .tools/$Name could not be started: $(($_.Exception.Message -split '\r?\n')[0])"
        Write-Host "workflow-hygiene: delete the folder .tools/$Name and run the check again."
        return $null
    }
    finally {
        Pop-Location
    }
}

$files = @(Get-WorkflowFiles)
if ($files.Count -eq 0) {
    Write-Host 'workflow-hygiene: nothing to do. There are no workflow or action files.'
    exit 0
}

$findings = $false
$failed = $false
$noColor = [bool] $env:NO_COLOR -or [Console]::IsOutputRedirected

if ($Only -contains 'pins') {
    $count = Test-Pins $files
    if ($count -gt 0) {
        $findings = $true
        Write-Host "workflow-hygiene: pins: $count action(s) or image(s) are not pinned."
    }
    else {
        Write-Host "workflow-hygiene: pins: every action in $($files.Count) file(s) is pinned."
    }
}

if ($Only -contains 'actionlint') {
    $workflows = @($files | Where-Object { $_ -clike '.github/workflows/*' })
    if ($workflows.Count -eq 0) {
        Write-Host 'workflow-hygiene: actionlint: nothing to do. There are no workflow files.'
    }
    else {
        $code = $null
        try {
            $program = Get-Actionlint
            $options = @()
            if ($noColor) {
                $options += '-no-color'
            }
            $configuration = Join-Path $root '.github/actionlint.yaml'
            if (Test-Path -LiteralPath $configuration -PathType Leaf) {
                $options += @('-config-file', $configuration)
            }
            $code = Invoke-Tool 'actionlint' $program ($options + $workflows)
        }
        catch {
            Write-Host "workflow-hygiene: actionlint: $($_.Exception.Message)"
        }
        # actionlint ends with 1 for a finding and with a higher code for its
        # own errors.
        if ($code -eq 0) {
            Write-Host "workflow-hygiene: actionlint: no finding in $($workflows.Count) workflow file(s)."
        }
        elseif ($code -eq 1) {
            $findings = $true
            Write-Host 'workflow-hygiene: actionlint: reported the findings above.'
        }
        else {
            $failed = $true
            Write-Host 'workflow-hygiene: actionlint: the check could not run.'
        }
    }
}

if ($Only -contains 'zizmor') {
    $code = $null
    try {
        $program = Get-Zizmor
        # Without "--offline", zizmor asks GitHub about the actions that the
        # workflows use, and needs a token for that.
        $options = @('--offline', '--no-progress', '--color', ($noColor ? 'never' : 'auto'))
        $configuration = Join-Path $root '.github/zizmor.yml'
        if (Test-Path -LiteralPath $configuration -PathType Leaf) {
            $options += @('--config', $configuration)
        }
        # zizmor also checks the Dependabot configuration, for example its
        # cooldown.
        $inputs = @($files)
        foreach ($name in '.github/dependabot.yml', '.github/dependabot.yaml') {
            if (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf) {
                $inputs += $name
            }
        }
        $code = Invoke-Tool 'zizmor' $program ($options + $inputs)
    }
    catch {
        Write-Host "workflow-hygiene: zizmor: $($_.Exception.Message)"
    }
    # zizmor ends with 10 or more for a finding and with a lower code for its
    # own errors.
    if ($code -eq 0) {
        Write-Host "workflow-hygiene: zizmor: no finding in $($inputs.Count) file(s)."
    }
    elseif ($null -ne $code -and $code -ge 10) {
        $findings = $true
        Write-Host 'workflow-hygiene: zizmor: reported the findings above.'
    }
    else {
        $failed = $true
        Write-Host 'workflow-hygiene: zizmor: the check could not run.'
    }
}

if ($failed) {
    exit $runError
}
exit ($findings ? 1 : 0)
