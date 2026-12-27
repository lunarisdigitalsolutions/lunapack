#requires -Version 7.4

<#
.SYNOPSIS
  Compares a ruleset file with the repository on GitHub, and applies it on
  request.

.DESCRIPTION
  Reads .github/rulesets/default-branch.json and the repository ruleset with
  the same name on GitHub, and prints what differs. Without -Apply this is a
  dry run that changes nothing. With -Apply the script creates the ruleset, or
  updates the one that has the same name.

  The script needs PowerShell 7.4 or later, the GitHub CLI (gh), and a
  sign-in. The dry run needs read access to the repository, and -Apply needs
  admin rights.

  Exit code 0 means that the repository matches the file, or that -Apply
  succeeded. 1 means that the dry run found a difference. 2 means that the
  script could not run, for example because gh is missing, nobody is signed
  in, or the rights are not enough.

.PARAMETER Apply
  Create or update the ruleset on GitHub. Without this switch nothing changes.

.PARAMETER Repository
  The repository as "owner/name". The default is the repository that gh finds
  for the current folder.

.PARAMETER File
  The ruleset file. The default is .github/rulesets/default-branch.json.

.EXAMPLE
  ./eng/github/apply-ruleset.ps1

.EXAMPLE
  ./eng/github/apply-ruleset.ps1 -Apply
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch] $Apply,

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
    $File = Join-Path $root '.github/rulesets/default-branch.json'
}

# The properties of a ruleset that the file decides. GitHub adds others, such
# as "id" and "created_at".
$comparedProperties = @('name', 'target', 'enforcement', 'bypass_actors', 'conditions', 'rules')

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

function Format-Value {
    param($Value)

    return ConvertTo-Json -InputObject $Value -Compress -Depth 20
}

# A value that GitHub fills in when a ruleset does not set it.
function Test-EmptyValue {
    param($Value)

    return $null -eq $Value -or
        ($Value -is [bool] -and -not $Value) -or
        ($Value -is [System.Collections.IList] -and $Value.Count -eq 0) -or
        ($Value -is [System.Collections.IDictionary] -and $Value.Count -eq 0)
}

# Names one entry of a list, so that two lists compare entry by entry.
function Get-EntryKey {
    param($Entry)

    if ($Entry -is [System.Collections.IDictionary]) {
        if ($Entry.Contains('type')) { return [string] $Entry['type'] }
        if ($Entry.Contains('context')) { return [string] $Entry['context'] }
        if ($Entry.Contains('actor_type')) { return "$($Entry['actor_type'])/$($Entry['actor_id'])" }
    }
    return Format-Value $Entry
}

# Adds one line for each difference between the file and GitHub. "+" is in
# the file only, "-" is on GitHub only, and "~" has another value.
function Compare-Value {
    param([string] $Path, $Wanted, $Actual, [System.Collections.Generic.List[string]] $Changes)

    if ($Wanted -is [System.Collections.IDictionary]) {
        if ($Actual -isnot [System.Collections.IDictionary]) {
            $Changes.Add("~ ${Path}: $(Format-Value $Actual) -> $(Format-Value $Wanted)")
            return
        }
        foreach ($key in $Wanted.Keys) {
            if ($Actual.Contains($key)) {
                Compare-Value "$Path.$key" $Wanted[$key] $Actual[$key] $Changes
            }
            elseif (-not (Test-EmptyValue $Wanted[$key])) {
                $Changes.Add("+ $Path.${key}: $(Format-Value $Wanted[$key])")
            }
        }
        foreach ($key in $Actual.Keys) {
            if (-not $Wanted.Contains($key) -and -not (Test-EmptyValue $Actual[$key])) {
                $Changes.Add("- $Path.${key}: $(Format-Value $Actual[$key])")
            }
        }
        return
    }
    if ($Wanted -is [System.Collections.IList]) {
        if ($Actual -isnot [System.Collections.IList]) {
            $Changes.Add("~ ${Path}: $(Format-Value $Actual) -> $(Format-Value $Wanted)")
            return
        }
        $wantedByKey = [ordered]@{}
        foreach ($entry in $Wanted) { $wantedByKey[(Get-EntryKey $entry)] = $entry }
        $actualByKey = [ordered]@{}
        foreach ($entry in $Actual) { $actualByKey[(Get-EntryKey $entry)] = $entry }
        foreach ($key in $wantedByKey.Keys) {
            if (-not $actualByKey.Contains($key)) {
                $Changes.Add("+ $Path[$key]")
            }
            elseif ($wantedByKey[$key] -is [System.Collections.IDictionary]) {
                Compare-Value "$Path[$key]" $wantedByKey[$key] $actualByKey[$key] $Changes
            }
        }
        foreach ($key in $actualByKey.Keys) {
            if (-not $wantedByKey.Contains($key)) {
                $Changes.Add("- $Path[$key]")
            }
        }
        return
    }
    if ((Format-Value $Wanted) -cne (Format-Value $Actual)) {
        $Changes.Add("~ ${Path}: $(Format-Value $Actual) -> $(Format-Value $Wanted)")
    }
}

function Select-Compared {
    param([System.Collections.IDictionary] $Ruleset)

    $selected = [ordered]@{}
    foreach ($property in $comparedProperties) {
        if ($Ruleset.Contains($property)) {
            $selected[$property] = $Ruleset[$property]
        }
    }
    return $selected
}

try {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) {
        throw "the ruleset file '$File' does not exist."
    }
    try {
        $wanted = Get-Content -LiteralPath $File -Raw | ConvertFrom-Json -AsHashtable -Depth 20
    }
    catch {
        throw "the ruleset file '$File' is not valid JSON: $($_.Exception.Message)"
    }
    foreach ($property in @('name', 'enforcement', 'rules')) {
        if ($wanted -isnot [System.Collections.IDictionary] -or -not $wanted.Contains($property)) {
            throw "the ruleset file '$File' has no '$property'."
        }
    }
    $name = [string] $wanted['name']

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
    # The name becomes part of an API address. It has exactly two parts, and
    # neither is "." or "..".
    if ($Repository -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$' -or ($Repository -split '/') -match '^\.{1,2}$') {
        throw "'$Repository' is not a repository in the form owner/name."
    }

    # Rulesets of the organization are left out. They are not changed here.
    $listed = Invoke-Gh @('api', '--method', 'GET', "repos/$Repository/rulesets", '-F', 'per_page=100', '-F', 'includes_parents=false')
    if ($listed.Code -ne 0) {
        throw "the rulesets of $Repository could not be read. The sign-in needs read access to the repository. $($listed.Errors)"
    }
    $matching = @(
        $listed.Output | ConvertFrom-Json -AsHashtable -Depth 20 |
            Where-Object { $_['name'] -ceq $name -and ($null -eq $_['source_type'] -or $_['source_type'] -eq 'Repository') }
    )
    if ($matching.Count -gt 1) {
        throw "$Repository has $($matching.Count) rulesets named '$name'. Delete or rename all but one."
    }

    $actual = $null
    $identifier = $null
    if ($matching.Count -eq 1) {
        $identifier = [string] $matching[0]['id']
        if ($identifier -notmatch '^\d+$') {
            throw "GitHub returned a ruleset without a numeric id."
        }
        $detail = Invoke-Gh @('api', '--method', 'GET', "repos/$Repository/rulesets/$identifier")
        if ($detail.Code -ne 0) {
            throw "the ruleset '$name' of $Repository could not be read. $($detail.Errors)"
        }
        $actual = $detail.Output | ConvertFrom-Json -AsHashtable -Depth 20
    }
}
catch {
    Write-Host "apply-ruleset: $($_.Exception.Message)"
    exit $runError
}

$changes = [System.Collections.Generic.List[string]]::new()
if ($null -eq $actual) {
    Write-Host "apply-ruleset: $Repository has no ruleset named '$name'. The file would create it:"
    Write-Host (ConvertTo-Json -InputObject (Select-Compared $wanted) -Depth 20)
}
else {
    Compare-Value 'ruleset' (Select-Compared $wanted) (Select-Compared $actual) $changes
    if ($changes.Count -eq 0) {
        Write-Host "apply-ruleset: the ruleset '$name' of $Repository matches the file. Nothing to do."
        exit 0
    }
    Write-Host "apply-ruleset: the ruleset '$name' of $Repository differs from the file."
    Write-Host '  + is in the file only, - is on GitHub only, ~ changes from the value on GitHub to the value in the file.'
    foreach ($change in $changes) {
        Write-Host "  $change"
    }
}

# A required check that no workflow reports blocks every pull request.
$contexts = @(
    $wanted['rules'] |
        Where-Object { $_['type'] -eq 'required_status_checks' } |
        ForEach-Object { $_['parameters']['required_status_checks'] } |
        ForEach-Object { [string] $_['context'] }
)
$workflowFolder = Join-Path $root '.github/workflows'
foreach ($context in $contexts) {
    $found = $false
    if (Test-Path -LiteralPath $workflowFolder -PathType Container) {
        $found = [bool] (
            Get-ChildItem -LiteralPath $workflowFolder -File |
                Where-Object { $_.Extension -in '.yml', '.yaml' } |
                Select-String -SimpleMatch -CaseSensitive -Pattern "name: $context" -List
        )
    }
    if (-not $found) {
        Write-Host "apply-ruleset: warning: no workflow in .github/workflows has a job named '$context'. The ruleset requires that status check, and no pull request can merge until a job reports it."
    }
}

if (-not $Apply) {
    Write-Host 'apply-ruleset: this was a dry run, and nothing was changed. Run the script with -Apply to change the repository.'
    exit $differenceCode
}

try {
    $permission = Invoke-Gh @('api', '--method', 'GET', "repos/$Repository", '--jq', '.permissions.admin')
    if ($permission.Code -ne 0) {
        throw "the rights on $Repository could not be read. $($permission.Errors)"
    }
    if ($permission.Output.Trim() -ne 'true') {
        throw "the sign-in has no admin rights on $Repository. A ruleset needs them. Nothing was changed."
    }
    if ($null -eq $actual) {
        $written = Invoke-Gh @('api', '--method', 'POST', "repos/$Repository/rulesets", '--input', $File)
    }
    else {
        $written = Invoke-Gh @('api', '--method', 'PUT', "repos/$Repository/rulesets/$identifier", '--input', $File)
    }
    if ($written.Code -ne 0) {
        throw "GitHub did not accept the ruleset. $($written.Errors) $($written.Output)"
    }
}
catch {
    Write-Host "apply-ruleset: $($_.Exception.Message)"
    exit $runError
}

$action = $null -eq $actual ? 'created' : 'updated'
Write-Host "apply-ruleset: $action the ruleset '$name' of $Repository."
exit 0
