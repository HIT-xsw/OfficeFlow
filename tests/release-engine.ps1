#Requires -Version 7.3
param([Parameter(Mandatory)][string]$Engine)
$ErrorActionPreference='Stop'
$engine=(Resolve-Path $Engine).Path
$base=Join-Path $PSScriptRoot '../artifacts'
[IO.Directory]::CreateDirectory($base)|Out-Null
$root=[IO.Directory]::CreateTempSubdirectory("of-boundary-").FullName
$OutputEncoding=[Text.UTF8Encoding]::new($false)
function Invoke-Example($req) {
   $reply=($req|ConvertTo-Json -Compress -Depth 7)|& $engine $root
   return ($reply|ConvertFrom-Json)
}
$sample=(Invoke-Example @{op='example';action='notice'}).result
$inp=$sample.files[0]
$hash=Get-FileHash -LiteralPath $inp
$req=@{op='run';action='notice';files=@($inp);template=$sample.template;options=@{engine='builtin'};output=$sample.output}
$lock=[IO.File]::Open($inp,'Open','Read','None')
try{
  $v=Invoke-Example $req
  if($v.ok -or (Get-ChildItem -LiteralPath $req.output -Filter '*.pdf')){throw 'Locked file was not rejected'}
}finally{$lock.Dispose()}
$long=$root
while($long.Length -lt 280){$long=Join-Path $long '中文 目录长路径'}
$req.output=$long
$result=Invoke-Example $req
if(!$result.ok -or $result.result.added -ne 2){throw 'Long output path failed'}
$req.output=$inp
$invalid=Invoke-Example $req
if($invalid.ok){throw 'Existing file used as directory'}
$req.output=$sample.output
$retry=Invoke-Example $req
if(!$retry.ok -or $retry.result.added -ne 2){throw 'Retry did not complete'}
if((Get-FileHash -LiteralPath $inp).Hash -ne $hash.Hash){throw 'Input altered'}
Write-Host 'PASS locked source, >280-character path, invalid output, alternate folder retry and original digest'
