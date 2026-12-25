#requires -Version 7.4

<#
.SYNOPSIS
  Compares the labels in .github/labels.json with the repository on GitHub,
  and creates or updates them on request.

.DESCRIPTION
  Prints which labels of the file are missing on GitHub and which have
  another color or description. Without -Apply this is a dry run that changes
  nothing. With -Apply the script creates the missing labels and updates the
  others.

  A label that is on GitHub and not in the file stays. The script lists such
  labels, and deletes them only with -Apply and -Prune together. Deleting a
  label removes it from every issue and pull request.

  The script needs PowerShell 7.4 or later, the GitHub CLI (gh), and a
  sign-in. The dry run needs read access to the repository. -Apply needs the
  Write role or higher: GitHub lets the Triage role put labels on issues, and
  not create, edit, or delete them.

  Exit code 0 means that GitHub matches the file, or that -Apply succeeded.
  1 means that the dry run found a difference. 2 means that the script could
  not run.

.PARAMETER Apply
  Create and update labels on GitHub. Without this switch nothing changes.

.PARAMETER Prune
  Also treat labels that are not in the file as a difference, and delete them
  when -Apply is set as well.

.PARAMETER Repository
  The repository as "owner/name". The default is the repository that gh finds
  for the current folder.

.PARAMETER File
  The labels file. The default is .github/labels.json.

.EXAMPLE
  ./eng/github/sync-labels.ps1

.EXAMPLE
  ./eng/github/sync-labels.ps1 -Apply
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch] $Apply,

    [switch] $Prune,

    [string] $Repository = '',

    [string] $File = ''
)

$ErrorActionPreference = 'Stop'

# Exit code for a difference in a dry run, and for a script that could not
# run.
$differenceCode = 1
$runError = 2

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
if (-not $File) {
    $File = Join-Path $root '.github/labels.json'
}

# Runs gh and returns its exit code, its output, and its error output.
function Invoke-Gh {
    param([string[]] $GhArguments)

    $all = & gh @GhArguments 2>&1
    $code = $LASTEXITCODE
    $output = @($all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
    $errors = @($all | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
    return [pscustomobject]@{
        Code   = $code
        Output = ($output -join "`n")
        Errors = ($errors -join "`n")
    }
}

# Reads the file and stops at the first entry that GitHub would not accept.
function Read-Labels {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) {
        throw "the labels file '$File' does not exist."
    }
    try {
        $entries = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json -AsHashtable -Depth 5 -NoEnumerate
    }
    catch {
        throw "the labels file '$File' is not valid JSON: $($_.Exception.Message)"
    }
    if ($entries -isnot [System.Collections.IList]) {
        throw "the labels file '$File' must be a JSON list of labels."
    }
    $labels = [System.Collections.Generic.List[object]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $entries) {
        if ($entry -isnot [System.Collections.IDictionary]) {
            throw "every entry of '$File' must be an object with name, color and description."
        }
        $name = [string] $entry['name']
        $color = ([string] $entry['color']).TrimStart('#')
        $description = [string] $entry['description']
        if ($name.Trim() -eq '' -or $name -ne $name.Trim() -or $name.Length -gt 50) {
            throw "the label name '$name' is empty, has a space at an end, or is longer than 50 characters."
        }
        if ($color -notmatch '^[0-9a-fA-F]{6}$') {
            throw "the color '$($entry['color'])' of the label '$name' is not six hexadecimal digits."
        }
        if ($description.Length -gt 100) {
            throw "the description of the label '$name' is longer than 100 characters."
        }
        if (-not $seen.Add($name)) {
            throw "the label '$name' is in the file more than once. GitHub does not tell upper and lower case apart."
        }
        $labels.Add([pscustomobject]@{ Name = $name; Color = $color.ToLowerInvariant(); Description = $description })
    }
    return , $labels
}

try {
    $wanted = Read-Labels

    if (-not (Get-Command -Name gh -ErrorAction SilentlyContinue)) {
        throw "the GitHub CLI was not found. Install it from https://cli.github.com and run 'gh auth login'."
    }
    $status = Invoke-Gh @('auth', 'status')
    if ($status.Code -ne 0) {
        throw "the GitHub CLI is not signed in. Run 'gh auth login'. $($status.Errors)"
    }

    if (-not $Repository) {
        Push-Location -LiteralPath $root
        try {
            $view = Invoke-Gh @('repo', 'view', '--json', 'nameWithOwner', '--jq', '.nameWithOwner')
        }
        finally {
            Pop-Location
        }
        if ($view.Code -ne 0 -or -not $view.Output.Trim()) {
            throw "the GitHub repository of this folder could not be found. Name it with -Repository owner/name. $($view.Errors)"
        }
        $Repository = $view.Output.Trim()
    }
    # Exactly two parts, and neither is "." or "..".
    if ($Repository -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$' -or ($Repository -split '/') -match '^\.{1,2}$') {
        throw "'$Repository' is not a repository in the form owner/name."
    }

    $listed = Invoke-Gh @('label', 'list', '--repo', $Repository, '--json', 'name,color,description', '--limit', '1000')
    if ($listed.Code -ne 0) {
        throw "the labels of $Repository could not be read. The sign-in needs read access to the repository. $($listed.Errors)"
    }
    $actual = @{}
    $remote = $listed.Output | ConvertFrom-Json -AsHashtable -Depth 5 -NoEnumerate
    foreach ($label in $remote) {
        $actual[([string] $label['name']).ToLowerInvariant()] = $label
    }
}
catch {
    Write-Host "sync-labels: $($_.Exception.Message)"
    exit $runError
}

$create = [System.Collections.Generic.List[object]]::new()
$update = [System.Collections.Generic.List[object]]::new()
foreach ($label in $wanted) {
    $existing = $actual[$label.Name.ToLowerInvariant()]
    if ($null -eq $existing) {
        $create.Add($label)
        Write-Host "  + create '$($label.Name)' (#$($label.Color)): $($label.Description)"
        continue
    }
    $differences = @()
    if (([string] $existing['color']).ToLowerInvariant() -ne $label.Color) {
        $differences += "color #$(([string] $existing['color']).ToLowerInvariant()) -> #$($label.Color)"
    }
    if ([string] $existing['description'] -cne $label.Description) {
        $differences += "description '$($existing['description'])' -> '$($label.Description)'"
    }
    if ($differences.Count -gt 0) {
        $update.Add($label)
        Write-Host "  ~ update '$($label.Name)': $($differences -join ', ')"
    }
}

$wantedNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($label in $wanted) { $null = $wantedNames.Add($label.Name) }
$extra = @($actual.Values | ForEach-Object { [string] $_['name'] } | Where-Object { -not $wantedNames.Contains($_) } | Sort-Object)
foreach ($name in $extra) {
    if ($Prune) {
        Write-Host "  - delete '$name', which is not in the file"
    }
    else {
        Write-Host "  = keep '$name', which is not in the file"
    }
}

$delete = $Prune ? $extra : @()
$count = $create.Count + $update.Count + $delete.Count
if ($count -eq 0) {
    Write-Host "sync-labels: the labels of $Repository match the file. Nothing to do."
    exit 0
}
if (-not $Apply) {
    Write-Host "sync-labels: $($create.Count) to create, $($update.Count) to update, $($delete.Count) to delete in $Repository."
    Write-Host 'sync-labels: this was a dry run, and nothing was changed. Run the script with -Apply to change the repository.'
    exit $differenceCode
}

# The name of a label comes last, behind "--". gh then takes it as a name,
# also when it starts with "-" like an option.
$failed = 0
foreach ($label in $create) {
    $result = Invoke-Gh @('label', 'create', '--repo', $Repository, '--color', $label.Color, '--description', $label.Description, '--', $label.Name)
    if ($result.Code -ne 0) {
        $failed++
        Write-Host "sync-labels: the label '$($label.Name)' could not be created. $($result.Errors)"
    }
}
foreach ($label in $update) {
    $result = Invoke-Gh @('label', 'edit', '--repo', $Repository, '--color', $label.Color, '--description', $label.Description, '--', $label.Name)
    if ($result.Code -ne 0) {
        $failed++
        Write-Host "sync-labels: the label '$($label.Name)' could not be updated. $($result.Errors)"
    }
}
foreach ($name in $delete) {
    $result = Invoke-Gh @('label', 'delete', '--repo', $Repository, '--yes', '--', $name)
    if ($result.Code -ne 0) {
        $failed++
        Write-Host "sync-labels: the label '$name' could not be deleted. $($result.Errors)"
    }
}
if ($failed -gt 0) {
    Write-Host "sync-labels: $failed change(s) failed. Creating, editing, and deleting labels needs the Write role or higher on $Repository."
    exit $runError
}
Write-Host "sync-labels: created $($create.Count), updated $($update.Count), deleted $($delete.Count) label(s) in $Repository."
exit 0
