#Requires -Version 7.3
param([string]$Engine, [string]$PackageSource, [switch]$DataOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = Split-Path -Parent $PSScriptRoot
if (!$Engine) { $Engine = Join-Path $repo 'bin/engine/OfficeFlow.Engine.exe' }
$Engine = (Get-Item -LiteralPath $Engine).FullName
if ($PackageSource) { $PackageSource = (Get-Item -LiteralPath $PackageSource).FullName }
$base = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$scratch = [IO.Directory]::CreateDirectory((Join-Path $base ('officeflow-ci-' + [guid]::NewGuid().ToString('N')))).FullName
Write-Host "Synthetic runs and test builds: $scratch"
$old = @{}
foreach ($key in 'TEMP','TMP','OFFICEFLOW_TEST_DIR','OFFICEFLOW_TEST_WORD_SMOKE','OFFICEFLOW_CONTROL','OFFICEFLOW_TEST_CRASH','OFFICEFLOW_TEST_MODE','OFFICEFLOW_OCR','OFFICEFLOW_SOFFICE') {
    $old[$key] = [Environment]::GetEnvironmentVariable($key)
    [Environment]::SetEnvironmentVariable($key,$null)
}
$env:TEMP = $env:TMP = $env:OFFICEFLOW_TEST_DIR = $scratch

function Invoke-TestProject([string]$Folder,[string]$Name,[string[]]$AppArgs = @()) {
    $project = Join-Path $repo "tests/$Folder/$Name.csproj"
    $extra = if ($PackageSource) { '--source',$PackageSource,'-p:NuGetAudit=false' }
    dotnet build $project --configuration Release --artifacts-path "$scratch/compiled" --nologo @extra
    $dll = Get-Item -LiteralPath "$scratch/compiled/bin/$Name/release/$Name.dll"
    dotnet $dll.FullName @AppArgs
}
Push-Location -LiteralPath $scratch
try {
    Invoke-TestProject Batches BatchChecks @('--engine',$Engine)
    if ($DataOnly) { return }
    & "$repo/tests/Batches/InvoiceSmoke.ps1" -Engine $Engine -Scratch $scratch -StructuredOnly
    $fonts = @('Deng.ttf','simhei.ttf','simkai.ttf') | Where-Object { Test-Path -LiteralPath "$env:WINDIR/Fonts/$_" }
    if (!$fonts -and !(Test-Path -LiteralPath (Join-Path (Split-Path -Parent $Engine) 'fonts/NotoSansSC-Regular.ttf'))) {
        Write-Warning 'Chinese fonts unavailable. Skipping font-dependent PDF and Office checks. Run them on a Chinese Windows test image before release.'
        return
    }
    Invoke-TestProject Documents DocumentChecks
    node "$repo/tests/reliability.cjs" $Engine
    # media.cjs expects a working directory with a public/logo.png.
    $null = New-Item -ItemType Directory -Path public
    Copy-Item -LiteralPath "$repo/public/logo.png" -Destination public
    node "$repo/tests/media.cjs" $Engine
    node "$repo/tests/smoke.cjs" $Engine
    node "$repo/tests/control.cjs" $Engine
    if ($Engine -eq [IO.Path]::GetFullPath("$repo/bin/engine/OfficeFlow.Engine.exe")) {
        node --experimental-strip-types "$repo/templates/verify.mjs" --engine
    }
} finally {
    Pop-Location
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key]) }
}
