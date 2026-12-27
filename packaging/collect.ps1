#Requires -Version 7.3
# Group already-tested builds for manual review. No network, tag creation or uploads.
[CmdletBinding()]
param(
    [string]$Artifacts=(Join-Path $PSScriptRoot '../artifacts/rc'),
    [string]$Output
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$base=(Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$art=(Get-Item -LiteralPath $Artifacts).FullName
$version=(Get-Content -Raw -LiteralPath "$base/package.json"|ConvertFrom-Json).version
if($version -notmatch '^\d+\.\d+\.\d+(-[A-Za-z0-9.-]+)?$'){throw 'Unexpected version'}
if(!$Output){$Output=Join-Path $base "release/OfficeFlow-$version"}
$dest=[IO.Path]::GetFullPath($Output)
if(Test-Path -LiteralPath $dest){throw 'Please select a new release directory.'}
if(git -C $base status --porcelain){throw 'Review and commit the complete source before assembling a release.'}
$head=git -C $base rev-parse --verify HEAD
$assets=[ordered]@{}
foreach($variant in 'Full','Lite'){
    $dir=Join-Path $art $variant
    $pkg=Join-Path $dir 'OfficeFlow-win-x64/resources/app'
    $manifest=Get-Content -Raw -LiteralPath "$pkg/dist/licenses/components.json"|ConvertFrom-Json
    if($manifest.edition -ine $variant -or (Get-Content -Raw -LiteralPath "$pkg/package.json"|ConvertFrom-Json).version -ne $version){throw "Unexpected build in $dir"}
    $expected=Get-Content -LiteralPath "$dir/OfficeFlow-SHA256SUMS.txt"
    foreach($part in 'Setup-win-x64.exe','win-x64.zip'){
        $src=Join-Path $dir "OfficeFlow-$part"
        $sha=(Get-FileHash -LiteralPath $src).Hash.ToLowerInvariant()
        if($expected -notcontains "$sha  OfficeFlow-$part"){throw "Unverified file $src"}
        $assets["OfficeFlow-$variant-$part"]=@($src,$sha)
    }
}
$null=[IO.Directory]::CreateDirectory($dest)
foreach($name in $assets.Keys){
    [IO.File]::Copy($assets[$name][0],(Join-Path $dest $name))
}
git -C $base archive --format=zip --prefix=OfficeFlow/ -o "$dest/OfficeFlow-$version-source.zip" $head
git -C $base archive --format=zip --prefix=OfficeFlow-Templates/ -o "$dest/OfficeFlow-Templates-$version.zip" "$head^{tree}:templates/community"
$files=@(Get-ChildItem -File -LiteralPath $dest|Sort-Object Name)
if($files.Count -ne 6){throw 'Missing release asset'}
$lines=foreach($file in $files){
    $hash=(Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    if($assets.Contains($file.Name) -and $assets[$file.Name][1] -ne $hash){throw "Mismatch $file"}
    "$hash  $($file.Name)"
}
[IO.File]::WriteAllLines((Join-Path $dest 'SHA256SUMS.txt'),[string[]]$lines,[Text.Encoding]::ASCII)
Write-Output "Review $dest before publishing. Source revision $head"
