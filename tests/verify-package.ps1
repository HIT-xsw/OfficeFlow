# Run with Windows PowerShell 5.1 after npm run package.
# Local build products only. Test the same extraction code as the UI without
# starting Main, registering the application, or creating any shortcuts.
[CmdletBinding()]
param([string]$Directory)
$ErrorActionPreference = 'Stop'
if (!$Directory) { $Directory = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '../artifacts/lite' }
if ($PSVersionTable.PSEdition -ne 'Desktop') {throw 'Use Windows PowerShell for .NET Framework reflection.'}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.Windows.Forms
$root = (Resolve-Path -LiteralPath $Directory).Path
$installer = Join-Path $root 'OfficeFlow-Setup-win-x64.exe'
$expected = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $root 'OfficeFlow-win-x64.zip')).Hash
$assembly = [Reflection.Assembly]::LoadFile($installer)
$bytes = $assembly.GetManifestResourceStream('OfficeFlow.zip')
try {
    $digest = (Get-FileHash -Algorithm SHA256 -InputStream $bytes).Hash
    if ($digest -ne $expected) { throw 'Installer payload mismatch' }
    $bytes.Position = 0
    $archive = New-Object IO.Compression.ZipArchive($bytes)
    $payload = @($archive.Entries | Where-Object { $_.Name })
    $extra = @($payload | Where-Object { $_.FullName -match '(^|[\\/])(UserData|node_modules|\.git|\.env|runs)[\\/]|[.](pdb|sqlite\d*|log|bak|tmp)$' })
    if ($extra.Count) { throw ('Unexpected content ' + $extra[0].FullName) }
    if (@($payload | Where-Object { $_.Name -like '*.officeflow.json' }).Count -lt 3 -or @($payload | Where-Object { $_.Name -like '*.officeflow.zip' }).Count -lt 6) {throw 'Template count mismatch'}
    $name = 'check ' + [char]0x7eb8 + [char]0x821f + '-' + [guid]::NewGuid().ToString('N').Substring(0,8)
    $target = Join-Path $root $name
    $method = $assembly.GetType('Setup').GetMethod('Extract',[Reflection.BindingFlags]'Static,NonPublic')
    $arguments = [object[]]::new(3)
    $arguments[0] = $target.PSObject.BaseObject
    $arguments[1] = $archive.PSObject.BaseObject
    $arguments[2] = [Action]{}
    $null = $method.Invoke($null,$arguments)
    if (Test-Path (Join-Path $target 'portable.flag')) {throw 'Installed build should not be portable'}
    $portable = Join-Path $root 'OfficeFlow-win-x64'
    if (!(Test-Path (Join-Path $portable 'portable.flag'))) {throw 'Portable marker is missing'}
    foreach($file in (Get-ChildItem $target -Recurse -File)) {
        $orig = Join-Path $portable $file.FullName.Substring($target.Length + 1)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $orig).Hash) {throw ('Different content ' + $orig)}
    }
    if ((Get-ChildItem $target -Recurse -File).Count -ne $payload.Count-1) {throw 'Missing packaged entry'}
    Write-Output ('PASS ' + $payload.Count + ' entries, matching installer payload and extracted files: ' + $target)
} finally {
    if($archive) { $archive.Dispose() }
    $bytes.Dispose()
}
