<#
.SYNOPSIS
    Builds the public release of Smithing Suite and packages it for Steam Workshop and Nexus.

.DESCRIPTION
    Builds Release x64 with -p:PublicRelease=true into a temporary stage (never into the game folder), verifies
    that optional logging defaults to OFF, checks the files for developer paths and names, and writes:
        <OutDir>\workshop\SmithingSuite\         module folder (Workshop upload)
        <OutDir>\SmithingSuite-<version>.zip     Nexus archive (root folder SmithingSuite/)
        <OutDir>\WorkshopCreate.xml              first upload (visibility Private)
        <OutDir>\WorkshopUpdate.xml              later updates (needs the item id: -ItemId, or entered once by hand)
        <OutDir>\preview.png
    Previous outputs are only replaced when the marker file <OutDir>\.smithingsuite-package (written by this script)
    exists; other files in OutDir are left alone. An OutDir inside a Bannerlord game folder is refused.
    It does not upload anything. Needs Bannerlord, MCM and UIExtenderEx installed (src\Directory.Build.props)
    and the Visual Studio Build Tools (MSBuild).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\package.ps1 -OutDir D:\out -ChangeNotes "Fixes."

.PARAMETER ItemId
    Workshop item id for WorkshopUpdate.xml. Without it, an id already in the existing WorkshopUpdate.xml is kept.

.PARAMETER AllowDirty
    For testing only: package although the git tree has uncommitted or untracked files.

.PARAMETER DescriptionFile
    Workshop description, default docs\release\steam-workshop-description.txt (max 8000 characters).

.PARAMETER PreviewImage
    Workshop preview image, default docs\release\preview.png (smaller than 1 MB).
#>
param(
    [string]$OutDir = 'C:\SchattenwolfRelease\SmithingSuite',
    [switch]$AllowDirty,
    [string]$DescriptionFile,
    [string]$PreviewImage,
    [string]$ChangeNotes,
    [ValidatePattern('^\d*$')]
    [string]$ItemId
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$src = Join-Path $repo 'src'
if (-not $DescriptionFile) { $DescriptionFile = Join-Path $repo 'docs\release\steam-workshop-description.txt' }
if (-not $PreviewImage) { $PreviewImage = Join-Path $repo 'docs\release\preview.png' }
$OutDir = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir))

# Never write into the game: the launcher would load a second copy of the mod.
for ($dir = $OutDir; $dir; $dir = [IO.Path]::GetDirectoryName($dir)) {
    if ((Split-Path -Leaf $dir) -eq 'Mount & Blade II Bannerlord' -or
        (Test-Path -LiteralPath (Join-Path $dir 'Modules\Native\SubModule.xml')) -or
        (Test-Path -LiteralPath (Join-Path $dir 'bin\Win64_Shipping_Client\Bannerlord.exe'))) {
        throw "OutDir must not be inside a Bannerlord game folder: $OutDir"
    }
}

# --- Preconditions -----------------------------------------------------------
if (-not $AllowDirty) {
    $status = @(& git -C $repo status --porcelain)
    if ($LASTEXITCODE -ne 0) { throw 'git status failed; cannot prove that the tree is clean.' }
    if ($status.Count -gt 0) { throw "The git tree is not clean ($($status.Count) entries). Commit first (-AllowDirty is for testing only)." }
}

# Names and addresses that must not ship. They are personal, so they live in an untracked file, not in this script.
$termsFile = Join-Path $PSScriptRoot 'private-terms.local.txt'
if (-not (Test-Path -LiteralPath $termsFile -PathType Leaf)) {
    throw "Missing $termsFile (one private term per line: names, mail parts, local folder names). Create it before packaging."
}
$privateTerms = @(Get-Content -LiteralPath $termsFile -Encoding utf8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($privateTerms.Count -eq 0) { throw "No terms in $termsFile; the private text check would check nothing." }

if (-not (Test-Path -LiteralPath $DescriptionFile -PathType Leaf)) { throw "Workshop description missing: $DescriptionFile" }
$description = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $DescriptionFile).ProviderPath, [Text.Encoding]::UTF8).Replace("`r`n", "`n").Trim()
if ($description.Length -eq 0) { throw "Workshop description is empty: $DescriptionFile" }
if ($description.Length -gt 8000) { throw "Workshop description has $($description.Length) characters, Steam allows 8000: $DescriptionFile" }
if (-not (Test-Path -LiteralPath $PreviewImage -PathType Leaf)) { throw "Preview image missing: $PreviewImage" }
if ((Get-Item -LiteralPath $PreviewImage).Length -ge 1MB) { throw "Preview image must be smaller than 1 MB: $PreviewImage" }

[xml]$subModule = Get-Content -LiteralPath (Join-Path $src 'SubModule.xml') -Raw
[xml]$project = Get-Content -LiteralPath (Join-Path $src 'SmithingSuite.csproj') -Raw
$version = @($project.Project.PropertyGroup | ForEach-Object { $_.SelectSingleNode('*[local-name()="ModVersion"]') } | Where-Object { $_ })[0].InnerText
if ($subModule.Module.Version.value -ne "v$version") { throw "SubModule.xml version does not match ModVersion $version." }
$gameVersion = @($subModule.Module.DependedModules.DependedModule | Where-Object { $_.Id -eq 'Native' })[0].DependentVersion
if (-not $ChangeNotes) { $ChangeNotes = "Version $version" }

$msbuild = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
if (-not (Test-Path -LiteralPath $msbuild)) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = $null
    if (Test-Path -LiteralPath $vswhere) {
        $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    }
    if (-not $msbuild) { throw 'MSBuild.exe not found (install the Visual Studio Build Tools).' }
}

# --- Helpers -----------------------------------------------------------------
function Test-ForbiddenText([string[]]$Files) {
    $pattern = [regex]('(?i)' + (@('[\\/]Users[\\/]') + @($privateTerms | ForEach-Object { [regex]::Escape($_) }) -join '|'))
    $bad = @()
    foreach ($file in $Files) {
        $bytes = [IO.File]::ReadAllBytes($file)
        $texts = @([Text.Encoding]::GetEncoding(28591).GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
        $hits = @($texts | ForEach-Object { $pattern.Matches($_) } | ForEach-Object { $_.Value } | Sort-Object -Unique)
        if ($hits.Count -gt 0) { $bad += '{0}: {1}' -f (Split-Path -Leaf $file), ($hits -join ', ') }
    }
    if ($bad.Count -gt 0) { throw "Private text found in release files:`n$($bad -join "`n")" }
}

function Write-TaskXml([string]$Path, [string]$ModuleFolder, [bool]$Create) {
    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Indent = $true
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    # Entitize keeps line breaks inside attribute values (&#xA;).
    $settings.NewLineHandling = [System.Xml.NewLineHandling]::Entitize
    $writer = [System.Xml.XmlWriter]::Create($Path, $settings)
    function Add-Value([string]$Name, [string]$Value) {
        $writer.WriteStartElement($Name)
        $writer.WriteAttributeString('Value', $Value)
        $writer.WriteEndElement()
    }
    try {
        $writer.WriteStartDocument()
        $writer.WriteStartElement('Tasks')
        if ($Create) {
            $writer.WriteStartElement('CreateItem')
            $writer.WriteEndElement()
        }
        else {
            $writer.WriteStartElement('GetItem')
            Add-Value 'ItemId' $(if ($ItemId) { $ItemId } else { 'PUT-ITEM-ID-HERE' })
            $writer.WriteEndElement()
        }
        $writer.WriteStartElement('UpdateItem')
        Add-Value 'ModuleFolder' $ModuleFolder
        if ($Create) { Add-Value 'ItemDescription' $description }
        else { Add-Value 'ChangeNotes' $ChangeNotes }
        $writer.WriteStartElement('Tags')
        foreach ($tag in 'Singleplayer', 'Utility', 'UI', $gameVersion) { Add-Value 'Tag' $tag }
        $writer.WriteEndElement()
        if ($Create) {
            Add-Value 'Image' (Join-Path $OutDir 'preview.png')
            Add-Value 'Visibility' 'Private'
        }
        $writer.WriteEndElement()
        $writer.WriteEndElement()
        $writer.WriteEndDocument()
    }
    finally {
        $writer.Close()
    }
}

# --- Previous outputs (checked before the build, so a refusal costs nothing) -
$workshop = Join-Path $OutDir 'workshop'
$module = Join-Path $workshop 'SmithingSuite'
$zip = Join-Path $OutDir "SmithingSuite-$version.zip"
$createXml = Join-Path $OutDir 'WorkshopCreate.xml'
$updateXml = Join-Path $OutDir 'WorkshopUpdate.xml'
$previewOut = Join-Path $OutDir 'preview.png'
$marker = Join-Path $OutDir '.smithingsuite-package'
if (-not (Test-Path -LiteralPath $marker -PathType Leaf)) {
    $foreign = @($module, $zip, $createXml, $updateXml, $previewOut | Where-Object { Test-Path -LiteralPath $_ })
    if ($foreign.Count -gt 0) {
        throw "Not overwriting files this script did not write (no $marker):`n$($foreign -join "`n")"
    }
}
if (-not $ItemId -and (Test-Path -LiteralPath $updateXml -PathType Leaf)) {
    # An unreadable file throws here rather than losing an id the publisher typed in.
    [xml]$previous = Get-Content -LiteralPath $updateXml -Raw
    $node = $previous.SelectSingleNode('/Tasks/GetItem/ItemId')
    $entered = if ($node) { $node.GetAttribute('Value').Trim() } else { '' }
    if ($entered -match '^\d+$') { $ItemId = $entered }
    elseif ($entered -ne 'PUT-ITEM-ID-HERE') { throw "Unexpected item id '$entered' in $updateXml; fix it or pass -ItemId." }
}

# --- Build into a temporary stage -------------------------------------------
$temp = Join-Path ([IO.Path]::GetTempPath()) ('SmithingSuite-package-' + [Guid]::NewGuid().ToString('N'))
try {
    $stageModules = Join-Path $temp 'Modules'
    New-Item -ItemType Directory -Path $stageModules -Force | Out-Null
    # Forward slash at the end: a trailing backslash would escape the closing quote of the argument.
    # PathMap also covers the temporary folder, so generated sources leave no user path in the PDB (%2C = comma).
    & $msbuild (Join-Path $src 'SmithingSuite.csproj') -restore -t:Rebuild -nologo -v:minimal `
        -p:Configuration=Release -p:Platform=x64 -p:PublicRelease=true `
        "-p:BannerlordModulesPath=$stageModules" "-p:OutDir=$temp/out/" "-p:BaseIntermediateOutputPath=$temp/obj/" `
        "-p:PathMap=$src=SmithingSuite%2C$temp=SmithingSuiteBuild"
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed with exit code $LASTEXITCODE." }

    $stage = Join-Path $stageModules 'SmithingSuite'
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $stage

    # Loaded from bytes, reflection only: needs no game DLLs and does not lock the file.
    $dll = Join-Path $stage 'bin\Win64_Shipping_Client\SmithingSuite.dll'
    $assembly = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($dll))
    $type = $assembly.GetType('SmithingSuite.Logic.BuildDefaults', $true)
    $field = $type.GetField('ProofLogDefault')
    if ($null -eq $field) { throw 'Cannot verify ProofLogDefault in the built DLL.' }
    $value = $field.GetRawConstantValue()
    if (-not ($value -is [bool]) -or $value) { throw "The built DLL is not a public release build (ProofLogDefault=$value)." }
    Write-Output 'Verified: ProofLogDefault=False'

    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'tests\Check-NoUserPaths.ps1') -Path $stage
    if ($LASTEXITCODE -ne 0) { throw "Check-NoUserPaths.ps1 failed with exit code $LASTEXITCODE." }
    $packaged = @(Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object { $_.FullName })
    Test-ForbiddenText ($packaged + (Resolve-Path -LiteralPath $PreviewImage).ProviderPath + (Resolve-Path -LiteralPath $DescriptionFile).ProviderPath)

    # --- Outputs: only this script's own files are replaced ------------------
    if (Test-Path -LiteralPath $module) {
        $moduleXml = Join-Path $module 'SubModule.xml'
        if (-not (Test-Path -LiteralPath $moduleXml) -or ([xml](Get-Content -LiteralPath $moduleXml -Raw)).Module.Id.value -ne 'SmithingSuite') {
            throw "Not removing $module : it is not a previous Smithing Suite package."
        }
        Remove-Item -LiteralPath $module -Recurse -Force
    }
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    Set-Content -LiteralPath $marker -Value 'Written by tools\package.ps1: the outputs in this folder may be replaced.' -Encoding Ascii
    foreach ($old in $zip, $createXml, $updateXml) {
        if (Test-Path -LiteralPath $old -PathType Leaf) { Remove-Item -LiteralPath $old -Force }
    }
    New-Item -ItemType Directory -Path $workshop -Force | Out-Null
    Copy-Item -LiteralPath $stage -Destination $module -Recurse
    Copy-Item -LiteralPath $PreviewImage -Destination $previewOut -Force

    # Written entry by entry: Windows PowerShell 5.1 would store backslashes in the entry names.
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $packaged) {
            $entry = 'SmithingSuite/' + $file.Substring((Get-Item -LiteralPath $stage).FullName.Length + 1).Replace('\', '/')
            $full = Join-Path $module $entry.Substring('SmithingSuite/'.Length)
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $full, $entry) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }

    Write-TaskXml $createXml $module $true
    Write-TaskXml $updateXml $module $false
    Write-Output "Packaged Smithing Suite $version to $OutDir"
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Recurse -Force }
}
