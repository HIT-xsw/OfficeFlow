param([string]$InputFile,[string]$Task,[string]$Language,[string]$Pages='')
$ErrorActionPreference='Stop'
if (!$env:OFFICEFLOW_NODE -or !$env:OFFICEFLOW_OCR) {throw 'OCR_LANGUAGE_UNAVAILABLE'}
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
$env:ELECTRON_RUN_AS_NODE='1'
$env:OFFICEFLOW_SCAN=$InputFile
$env:OFFICEFLOW_PAGES=$Pages
& $env:OFFICEFLOW_NODE (Join-Path $PSScriptRoot 'reader.cjs')
exit $LASTEXITCODE
