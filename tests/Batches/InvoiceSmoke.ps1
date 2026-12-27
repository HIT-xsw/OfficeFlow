# All sources and results are local synthetic fixtures.
param([Parameter(Mandatory)][string]$Engine, [string]$Scratch = [IO.Path]::GetTempPath(), [switch]$StructuredOnly)
$ErrorActionPreference = 'Stop'
$Engine = (Get-Item -LiteralPath $Engine).FullName
$root = [IO.Directory]::CreateDirectory((Join-Path $Scratch ('invoice-' + [guid]::NewGuid().ToString('N')))).FullName
$OutputEncoding = [Text.UTF8Encoding]::new($false)
$number = '00123456789012345678'
$bill = '<Invoice xmlns="urn:fixture"><InvoiceNo>' + $number + '</InvoiceNo><IssueTime>2026-04-03T12:30:20</IssueTime><TotalAmountWithTax>320.00</TotalAmountWithTax><SellerName>测试单位</SellerName></Invoice>'
$xml = Join-Path $root '样本.xml'
$ofd = Join-Path $root '样本.ofd'
$pdf = Join-Path $root '样本.pdf'
$png = Join-Path $root '样本.png'
[IO.File]::WriteAllText($xml, $bill)
$zip = [IO.Compression.ZipFile]::Open($ofd, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in 'OFD.xml','Doc_0/Pages/Page_0/Content.xml') {
        $body = if ($name -eq 'OFD.xml') { '<OFD />' } else {
            '<Page><TextObject Boundary="10 10 80 6"><TextCode>发票号码：' + $number + '</TextCode></TextObject>' +
            '<TextObject Boundary="10 20 80 6"><TextCode>开票日期：2026年04月03日</TextCode></TextObject>' +
            '<TextObject Boundary="10 30 80 6"><TextCode>价税合计（小写）￥320.00</TextCode></TextObject></Page>'
        }
        $entry = [IO.StreamWriter]::new($zip.CreateEntry($name).Open())
        try { $entry.Write($body) } finally { $entry.Dispose() }
    }
} finally { $zip.Dispose() }
$n = [char]10
$printed = "BT /F 16 Tf 10 130 Td (Invoice No: $number) Tj ET BT /F 16 Tf 10 80 Td (Date: 2026-04-03) Tj ET BT /F 16 Tf 10 30 Td (Total: 320.00) Tj ET"
$objects = @(
    '<< /Type /Catalog /Pages 2 0 R >>'
    '<< /Type /Pages /Count 1 /Kids [3 0 R] >>'
    '<< /Type /Page /MediaBox [0 0 500 170] /Parent 2 0 R /Resources << /Font << /F 4 0 R >> >> /Contents 5 0 R >>'
    '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'
    "<< /Length $($printed.Length) >>$($n)stream$n$printed$($n)endstream"
)
$body = "%PDF-1.4$n"
$xref = "xref$($n)0 6$($n)0000000000 65535 f $n"
$i=0
foreach ($obj in $objects) {
    $xref += "$($body.Length.ToString('D10')) 00000 n $n"
    $body += "$((++$i)) 0 obj$n$obj$($n)endobj$n"
}
$body += "$($xref)trailer$($n)<< /Size 6 /Root 1 0 R >>$($n)startxref$($n)$($body.Length)$($n)%%EOF"
[IO.File]::WriteAllText($pdf, $body, [Text.Encoding]::ASCII)
function Submit-Invoice([string[]]$Files, [hashtable]$Options = @{}) {
    $request = @{op='run';action='invoice';files=$Files;output=(Join-Path $root '台账');options=$Options}
    $raw = ($request | ConvertTo-Json -Depth 8 -Compress) | & $Engine (Join-Path $root 'journal')
    $response = $raw | ConvertFrom-Json
    if (!$response.ok) {throw $raw}
    Write-Host $response.result.summary
    $response.result
}
$three = Submit-Invoice @($xml,$ofd,$pdf)
if ($three.summary -notmatch '计入 1 张，合计 320\.00 元。重复来源 2 份，待核 0 份') {throw ($three | ConvertTo-Json -Depth 6)}
if ((Submit-Invoice @($xml,$ofd,$pdf)).added -ne 0) {throw 'Duplicate execution generated another ledger'}
$ledger = [IO.Compression.ZipFile]::OpenRead((Join-Path $root '台账/发票台账.xlsx'))
try {
    foreach ($index in 1,2,3) {
        $entry = [IO.StreamReader]::new($ledger.GetEntry("xl/worksheets/sheet$index.xml").Open())
        try { $table = [xml]$entry.ReadToEnd() } finally { $entry.Dispose() }
        $data = $table.worksheet.sheetData.row
        if ($index -eq 1 -and ($data.Count -ne 2 -or $data[1].c[0].is.t.InnerText -ne $number -or $data[1].c[2].v -ne '320.00')) { throw 'Invoice ledger mismatch' }
        if ($index -eq 2 -and ($data.Count -ne 4 -or $table.DocumentElement.InnerText -notmatch 'TextCode' -or $table.DocumentElement.InnerText -notmatch '文字层')) {throw 'Invoice source tracing mismatch'}
    }
} finally { $ledger.Dispose() }
$other = Join-Path $root '冲突.xml'
[IO.File]::WriteAllText($other, $bill.Replace('320.00','321.00'))
$bad = Submit-Invoice @($xml,$other)
if ($bad.summary -notmatch '计入 0 张.*待核 2 份') {throw 'Conflicting invoice entered ledger'}
$fix = @{}
$fix[($bad.items | Where-Object { $_.source -eq $other }).rowId] = @{'发票号码'=$number;'开票日期'='2026-04-03';'价税合计'='320.00'}
if ((Submit-Invoice @($xml,$other) @{rowEdits=$fix}).summary -notmatch '计入 1 张.*重复来源 1 份') {throw 'Correction did not resolve conflict'}
[IO.File]::WriteAllText($other, $bill.Replace('320.00','-320.00'))
if ((Submit-Invoice @($other) @{rowEdits=$fix}).summary -notmatch '计入 0 张.*待核 1 份') {throw 'A stale correction or a reversal entered ledger'}
[IO.File]::WriteAllText($other, '<!DOCTYPE x [<!ENTITY a "x">]><Invoice>&a;</Invoice>')
if ((Submit-Invoice @($other)).summary -notmatch '计入 0 张.*待核 1 份') {throw 'Malformed XML accepted'}
[IO.File]::WriteAllText($other, $bill.Replace($number,'12345678'))
if ((Submit-Invoice @($other)).summary -notmatch '计入 0 张.*待核 1 份') {throw 'Missing invoice code accepted'}
if ($StructuredOnly) {
    Write-Host "Structured invoice checks passed. Fixtures: $root"
    return
}
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::new(1650,480)
$graphics = [Drawing.Graphics]::FromImage($image)
$font = [Drawing.Font]::new('Microsoft YaHei',36)
try {
    $graphics.Clear([Drawing.Color]::White)
    $graphics.DrawString("发票号码：$number",$font,[Drawing.Brushes]::Black,50,40)
    $graphics.DrawString('开票日期：2026年04月03日',$font,[Drawing.Brushes]::Black,50,170)
    $graphics.DrawString('价税合计：320.00',$font,[Drawing.Brushes]::Black,50,300)
    $image.Save($png, [Drawing.Imaging.ImageFormat]::Png)
} finally { $font.Dispose();$graphics.Dispose();$image.Dispose() }
$scan = Submit-Invoice @($png)
Write-Host ($scan.items[0].values | ConvertTo-Json -Compress)
if ($scan.summary -notmatch '计入 0 张.*待核 1 份' -or !$scan.items[0].evidence) {throw 'OCR invoice missed or silently accepted'}
$approved = @{}
$approved[$scan.items[0].rowId] = @{'发票号码'=$number;'开票日期'='2026-04-03';'价税合计'='320.00'}
if ((Submit-Invoice @($png) @{rowEdits=$approved}).summary -notmatch '计入 1 张，合计 320.00') {throw 'Image invoice correction failed'}
Write-Host "Invoice smoke passed. Fixtures: $root"
