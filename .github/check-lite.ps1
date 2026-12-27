#Requires -Version 7.3
param([string]$Artifacts = (Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/lite'))
$ErrorActionPreference='Stop'
$root = (Get-Item -LiteralPath $Artifacts).FullName
$folder = Join-Path $root 'OfficeFlow-win-x64'
$app = Join-Path $folder 'resources/app'
$legal = Join-Path $app 'dist/licenses'
$inventory = Get-Content -LiteralPath "$legal/index.json" -Raw | ConvertFrom-Json -AsHashtable
$component = Get-Content -LiteralPath "$legal/components.json" -Raw | ConvertFrom-Json -AsHashtable
if ($component.edition -ne 'lite' -or (Test-Path -LiteralPath "$app/packs")) { throw 'Expected lite build without optional packages.' }
foreach ($name in 'LICENSE','NOTICE','PRIVACY.md','THIRD_PARTY.md','INDEX.txt') {
    if (!(Get-Item -LiteralPath "$legal/$name").Length) { throw "Missing or empty $name" }
}
foreach ($name in 'PdfPig','SQLitePCLRaw.core','SQLitePCLRaw.provider.winsqlite3','fflate','Electron / Chromium') {
    if ($name -notin $inventory.sources.name) { throw "Missing from inventory: $name" }
}
if ('runtime' -notin $inventory.sources.group) { throw 'Missing .NET runtime inventory' }
foreach ($entry in $inventory.documents.GetEnumerator()) {
    $file = [IO.Path]::GetFullPath((Join-Path $legal $entry.Key))
    if (!$file.StartsWith($folder + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid notice path' }
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.Value.sha256) { throw "Notice checksum mismatch: $file" }
}
$checks = @(Get-Content -LiteralPath "$root/OfficeFlow-SHA256SUMS.txt")
$expected = @('OfficeFlow-win-x64.zip','OfficeFlow-Setup-win-x64.exe')
foreach ($line in $checks) {
    if ($line -notmatch '^([a-f0-9]{64})  (.+)$' -or $Matches[2] -notin $expected) { throw 'Malformed package checksum manifest' }
    $name = $Matches[2]
    $expected = @($expected | Where-Object { $_ -ne $name })
    if ((Get-FileHash -LiteralPath "$root/$name" -Algorithm SHA256).Hash -ne $Matches[1]) { throw "Package checksum mismatch: $name" }
}
if ($expected.Count) { throw 'Missing package checksum' }
Write-Host "Verified $($inventory.sources.Count) entries, $($inventory.documents.Count) notice hashes and $($checks.Count) package hashes."
