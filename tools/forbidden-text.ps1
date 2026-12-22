# Dot-sourced by package.ps1 and publish-steam.ps1.

# Personal names and addresses live in the untracked tools\private-terms.local.txt, one term per line.
function Get-PrivateTerms([string]$TermsFile) {
    $terms = @(Get-Content -LiteralPath $TermsFile -Encoding utf8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($terms.Count -eq 0) { throw "No terms in $TermsFile; the private text check would check nothing." }
    return $terms
}

# Throws if a file holds a path under a Windows user folder or one of the private terms (bytes read as
# single-byte text and as UTF-16LE at both offsets; each term also as its UTF-8 bytes).
function Test-ForbiddenText([string[]]$Files, [string[]]$PrivateTerms) {
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $variants = @($PrivateTerms | Where-Object { $_ } | ForEach-Object { $_; $latin1.GetString([Text.Encoding]::UTF8.GetBytes($_)) })
    $pattern = [regex]('(?i)' + (@('[\\/]Users[\\/]') + @($variants | ForEach-Object { [regex]::Escape($_) }) -join '|'))
    $bad = @()
    foreach ($file in $Files) {
        $bytes = [IO.File]::ReadAllBytes($file)
        $texts = @($latin1.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
        if ($bytes.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) }
        $hits = @($texts | ForEach-Object { $pattern.Matches($_) } | ForEach-Object { $_.Value } | Sort-Object -Unique)
        if ($hits.Count -gt 0) { $bad += '{0}: {1}' -f (Split-Path -Leaf $file), ($hits -join ', ') }
    }
    if ($bad.Count -gt 0) { throw "Private text found in release files:`n$($bad -join "`n")" }
}
