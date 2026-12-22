<#
.SYNOPSIS
    Uploads a released version of Smithing Suite to the Steam Workshop with SteamCMD.

.DESCRIPTION
    Takes the zip of a public GitHub Release (with -DryRun also a local zip), unpacks it into a new temporary folder, checks the
    module id, version and DLL, checks for user folder paths (and the private terms, if
    tools\private-terms.local.txt exists), writes a
    workshop_build_item VDF and runs SteamCMD. Only content and change note are sent: title, description,
    visibility, preview image and tags stay as they are. SteamCMD asks for the password and the Steam Guard code
    itself; this script never handles them. The Workshop item must already exist. The temporary folder is removed.
    After a successful upload it records a GitHub deployment "Steam Workshop" for the tag of the version with the
    GitHub CLI. It always acts as the account SchattenwolfMods, whichever gh account is active, so gh needs a
    sign-in for that account (gh auth login). Without it nothing is written on GitHub and the script only warns.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-steam.ps1 -Account <steam account>
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\publish-steam.ps1 -Version 1.0.1 -Account <steam account> -SteamCmd D:\steamcmd\steamcmd.exe

.PARAMETER Version
    Release to upload, for example 1.0.1. Default: the latest GitHub Release.

.PARAMETER ZipPath
    Check this local zip instead of downloading a release. Only with -DryRun.

.PARAMETER Account
    Steam account name (required without -DryRun).

.PARAMETER ItemId
    Workshop item id. Default: the content of docs\release\steam-item-id.txt.

.PARAMETER ChangeNote
    Change note on the Workshop page. Default: "Version X.Y.Z".

.PARAMETER SteamCmd
    Path of steamcmd.exe. Default: steamcmd.exe on PATH.

.PARAMETER DryRun
    Do everything except calling SteamCMD, and print the VDF.
#>
param(
    [ValidatePattern('^(v?\d+\.\d+\.\d+)?$')]
    [string]$Version,
    [string]$ZipPath,
    [string]$Account,
    [string]$ItemId,
    [string]$ChangeNote,
    [string]$SteamCmd = 'steamcmd.exe',
    [switch]$DryRun
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# The progress bar makes downloads in Windows PowerShell 5.1 very slow.
$ProgressPreference = 'SilentlyContinue'

$repo = Split-Path -Parent $PSScriptRoot
$githubRepo = 'SchattenwolfMods/BannerlordSmithingSuite'
$Version = $Version -replace '^v', ''

# --- Preconditions (before any download) -------------------------------------
if (-not $ItemId) {
    $itemIdFile = Join-Path $repo 'docs\release\steam-item-id.txt'
    if (Test-Path -LiteralPath $itemIdFile -PathType Leaf) { $ItemId = ([IO.File]::ReadAllText($itemIdFile)).Trim() }
}
if (-not $ItemId) {
    throw 'No Workshop item id. Pass -ItemId, or write the id into docs\release\steam-item-id.txt (create the item once first, see CONTRIBUTING.md).'
}
# Id 0 would make SteamCMD create a new item.
if ($ItemId -notmatch '^[1-9]\d*$') { throw "Not a Workshop item id: '$ItemId'" }

# A local zip has not necessarily passed the packaging checks, so it is never uploaded.
if ($ZipPath -and -not $DryRun) { throw '-ZipPath works only with -DryRun. An upload takes the zip of a GitHub Release.' }

if (-not $DryRun) {
    if (-not $Account) { throw 'Pass -Account <steam account name>.' }
    $command = Get-Command -Name $SteamCmd -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) { throw "SteamCMD not found: '$SteamCmd'. Install SteamCMD and pass -SteamCmd <path to steamcmd.exe>." }
    $SteamCmd = $command.Path
}

if ($ZipPath) {
    if (-not (Test-Path -LiteralPath $ZipPath -PathType Leaf)) { throw "Zip not found: $ZipPath" }
    $ZipPath = (Resolve-Path -LiteralPath $ZipPath).ProviderPath
}

$temp = Join-Path ([IO.Path]::GetTempPath()) ('SmithingSuite-steam-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Path $temp | Out-Null

    # --- Zip -----------------------------------------------------------------
    if (-not $ZipPath) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $api = "https://api.github.com/repos/$githubRepo/releases/" + $(if ($Version) { "tags/v$Version" } else { 'latest' })
        try { $release = Invoke-RestMethod -Uri $api -UseBasicParsing }
        catch { throw "No GitHub Release found at $api : $($_.Exception.Message)" }
        $Version = $release.tag_name -replace '^v', ''
        $name = "SmithingSuite-$Version.zip"
        $asset = @($release.assets | Where-Object { $_.name -eq $name })
        if ($asset.Count -ne 1) { throw "Release $($release.tag_name) has no file $name." }
        $ZipPath = Join-Path $temp $name
        Invoke-WebRequest -Uri $asset[0].browser_download_url -OutFile $ZipPath -UseBasicParsing
        Write-Output "Downloaded $name from release $($release.tag_name)"
    }

    # --- Unpack and verify ---------------------------------------------------
    $unpacked = Join-Path $temp 'content'
    Expand-Archive -LiteralPath $ZipPath -DestinationPath $unpacked
    $module = Join-Path $unpacked 'SmithingSuite'
    $subModulePath = Join-Path $module 'SubModule.xml'
    if (-not (Test-Path -LiteralPath $subModulePath -PathType Leaf)) { throw 'The zip holds no SmithingSuite\SubModule.xml.' }
    [xml]$subModule = Get-Content -LiteralPath $subModulePath -Raw
    if ($subModule.Module.Id.value -ne 'SmithingSuite') { throw "Unexpected module id '$($subModule.Module.Id.value)'." }
    $moduleVersion = $subModule.Module.Version.value -replace '^v', ''
    if ($Version -and $moduleVersion -ne $Version) { throw "The zip holds version $moduleVersion, expected $Version." }
    $Version = $moduleVersion
    if (-not (Test-Path -LiteralPath (Join-Path $module 'bin\Win64_Shipping_Client\SmithingSuite.dll') -PathType Leaf)) {
        throw 'The zip holds no SmithingSuite\bin\Win64_Shipping_Client\SmithingSuite.dll.'
    }
    Write-Output "Verified: SmithingSuite $Version"

    # User folder paths are always checked, the private terms only where the untracked list exists.
    . (Join-Path $PSScriptRoot 'forbidden-text.ps1')
    $termsFile = Join-Path $PSScriptRoot 'private-terms.local.txt'
    $privateTerms = @()
    if (Test-Path -LiteralPath $termsFile -PathType Leaf) { $privateTerms = @(Get-PrivateTerms $termsFile) }
    $files = @(Get-ChildItem -LiteralPath $unpacked -Recurse -File | ForEach-Object { $_.FullName })
    Test-ForbiddenText -Files $files -PrivateTerms $privateTerms
    Write-Output "Verified: no user folder paths, $($privateTerms.Count) private terms checked"

    # --- VDF -----------------------------------------------------------------
    if (-not $ChangeNote) { $ChangeNote = "Version $Version" }
    function ConvertTo-VdfString([string]$Value) { return $Value.Replace('\', '\\').Replace('"', '\"') }
    $vdfText = @(
        '"workshopitem"'
        '{'
        "`t`"appid`" `"261550`""
        "`t`"publishedfileid`" `"$ItemId`""
        "`t`"contentfolder`" `"$(ConvertTo-VdfString $module)`""
        "`t`"changenote`" `"$(ConvertTo-VdfString $ChangeNote)`""
        '}'
    ) -join "`r`n"
    $vdf = Join-Path $temp 'workshop_item.vdf'
    [IO.File]::WriteAllText($vdf, $vdfText, (New-Object System.Text.UTF8Encoding($false)))

    if ($DryRun) {
        Write-Output 'Dry run: SteamCMD is not called. VDF:'
        Write-Output $vdfText
        return
    }

    & $SteamCmd +login $Account +workshop_build_item $vdf +quit
    if ($LASTEXITCODE -ne 0) { throw "SteamCMD failed with exit code $LASTEXITCODE." }
    Write-Output "SteamCMD finished. Check the change note on the Workshop page: https://steamcommunity.com/sharedfiles/filedetails/changelog/$ItemId"

    # Shows the upload under "Deployments" on the GitHub repository. The upload is done, so a failure only warns.
    # The deployment shows its author publicly, so it is written as the repository owner, never as the active account.
    $owner = $githubRepo.Split('/')[0]
    $previousToken = $env:GH_TOKEN
    try {
        $token = & gh auth token --hostname github.com --user $owner
        if ($LASTEXITCODE -ne 0 -or -not $token) { throw "No gh sign-in for the account $owner." }
        $body = Join-Path $temp 'deployment.json'
        $env:GH_TOKEN = $token
        function Send-GitHub([string]$Path, [hashtable]$Data) {
            [IO.File]::WriteAllText($body, (ConvertTo-Json -InputObject $Data), (New-Object System.Text.UTF8Encoding($false)))
            $response = & gh api --method POST "repos/$githubRepo/$Path" --input $body
            if ($LASTEXITCODE -ne 0) { throw "gh api failed with exit code $LASTEXITCODE." }
            return ($response -join "`n" | ConvertFrom-Json)
        }
        $deployment = Send-GitHub 'deployments' @{
            ref = "v$Version"; environment = 'Steam Workshop'; description = "Version $Version"
            auto_merge = $false; required_contexts = @()
        }
        Send-GitHub "deployments/$($deployment.id)/statuses" @{
            state = 'success'; environment_url = "https://steamcommunity.com/sharedfiles/filedetails/?id=$ItemId"
        } | Out-Null
        Write-Output 'Recorded the GitHub deployment "Steam Workshop".'
    }
    catch {
        Write-Warning "The Workshop upload succeeded, but the GitHub deployment was not recorded: $($_.Exception.Message)"
    }
    finally {
        $env:GH_TOKEN = $previousToken
    }
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
