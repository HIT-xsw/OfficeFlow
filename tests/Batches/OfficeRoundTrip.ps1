#Requires -Version 7.3
# Use only a new synthetic fixture from VisionQuality.ps1, on an idle Office test machine.
param([Parameter(Mandatory)][string]$Fixtures)
$ErrorActionPreference='Stop'
$root=Get-Item -LiteralPath $Fixtures
if($root.Name -notmatch '^vision-quality-[a-f0-9]{32}$' -or !(Test-Path -LiteralPath (Join-Path $root.FullName 'metrics.csv'))){throw 'Run VisionQuality.ps1 first'}
if(Get-Process EXCEL,WINWORD -ErrorAction SilentlyContinue){throw 'Use an idle test machine. Existing Office processes are left alone.'}
$copies=[IO.Directory]::CreateDirectory((Join-Path $root.FullName ('office-'+[guid]::NewGuid().ToString('N')))).FullName
$doc=Join-Path $copies 'edit.docx'
$sheet=Join-Path $copies 'amounts.xlsx'
$inputDoc=@(Get-ChildItem -LiteralPath (Join-Path $root.FullName 'mixed-pdfWord') -Filter 'mixed-*.docx' -File)
$inputSheet=@(Get-ChildItem -LiteralPath (Join-Path $root.FullName 'mixed-pdfExcel') -Filter 'mixed-*.xlsx' -File|Sort-Object LastWriteTimeUtc -Descending)
if($inputDoc.Length -ne 1 -or $inputSheet.Length -ne 2){throw 'Expected a fresh synthetic run with corrected XLSX'}
[IO.File]::Copy($inputDoc[0].FullName,$doc)
[IO.File]::Copy($inputSheet[0].FullName,$sheet)
$w=$null;$d=$null
try {
    $w=New-Object -ComObject Word.Application
    if($w.Documents.Count -or $w.Visible){$w=$null;throw 'Word in use'}
    $w.DisplayAlerts=0
    $w.AutomationSecurity=3
    $d=$w.Documents.Open($doc,$false,$false,$false)
    if($d.Tables.Count -ne 2 -or !$d.Content.Text.Contains('Report')){throw 'Expected two editable tables and title'}
    $range=$d.Content
    if(!$range.Find.Execute('Report')){throw 'Title missing'}
    $range.Text='已核对月报'
    $d.Tables.Item(1).Cell(2,2).Range.Text='第一页交通费'
    $d.Tables.Item(2).Cell(2,2).Range.Text='第二页退款'
    $d.Save()
    $d.Close(0)
    $d=$null
    $d=$w.Documents.Open($doc,$false,$true,$false)
    if(!$d.Content.Text.Contains('已核对月报') -or !$d.Tables.Item(1).Cell(2,2).Range.Text.Contains('第一页交通费') -or !$d.Tables.Item(2).Cell(2,2).Range.Text.Contains('第二页退款')){throw 'Word edit lost'}
    Write-Host "PASS Word $($w.Version) title + both tables edited, saved and reopened"
} finally {
    try {if($d){$d.Close(0)}} finally {if($w){$w.Quit(0)}}
    $range=$null;$d=$null;$w=$null
    [GC]::Collect();[GC]::WaitForPendingFinalizers()
}
$x=$null;$book=$null
try {
    $x=New-Object -ComObject Excel.Application
    if($x.Workbooks.Count -or $x.Visible){$x=$null;throw 'Excel in use'}
    $x.DisplayAlerts=$false
    $x.AutomationSecurity=3
    $book=$x.Workbooks.Open($sheet,0,$false)
    $s=$book.Worksheets.Item(2)
    $ids=@('0007','0008','0009','0010')
    $amounts=@(1280.50,219.50,-80,80)
    for($i=0;$i -lt 4;$i++){
        $amount=$s.Cells.Item($i+2,3).Value2
        if($s.Cells.Item($i+2,1).Value2 -cne $ids[$i] -or $amount -isnot [double] -or $amount -ne $amounts[$i]){throw "Wrong ID or amount on row $($i+2)"}
    }
    $s.Range('C7').Formula='=SUM(C2:C5)'
    $s.Range('C8').Formula='=SUBTOTAL(9,C2:C5)'
    $s.Range('C9').Formula='=SUMIF(C2:C5,">0")'
    if($s.AutoFilterMode){$s.AutoFilterMode=$false}
    $null=$s.Range('A1:J5').AutoFilter(3,'<0')
    $s.Calculate()
    if($s.Range('C7').Value2 -ne 1500 -or $s.Range('C8').Value2 -ne -80 -or $s.Range('C9').Value2 -ne 1580){throw 'Filter or calculation mismatch'}
    $book.Save()
    $book.Close($false)
    $book=$null
    $book=$x.Workbooks.Open($sheet,0,$true)
    $s=$book.Worksheets.Item(2)
    if(!$s.FilterMode -or $s.Range('C7').Value2 -ne 1500 -or $s.Range('C8').Value2 -ne -80){throw 'Excel saved state lost'}
    Write-Host "PASS Excel $($x.Version) 0007-0010 numeric amounts, total 1500, positive 1580, filtered -80, saved and reopened"
} finally {
    try {if($book){$book.Close($false)}} finally {if($x){$x.Quit()}}
    $s=$null;$book=$null;$x=$null
    [GC]::Collect();[GC]::WaitForPendingFinalizers()
}
