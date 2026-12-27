#Requires -Version 7.0
# Example: pwsh -File tests/Batches/VisionSmoke.ps1 -Engine path/to/OfficeFlow.Engine.exe
# All documents and output are synthetic and written to a new private test directory.
param([Parameter(Mandatory)][string]$Engine, [string]$Scratch = [IO.Path]::GetTempPath())
$ErrorActionPreference = 'Stop'
$Engine = (Get-Item -LiteralPath $Engine).FullName
$root = [IO.Directory]::CreateDirectory((Join-Path $Scratch ('vision-smoke-' + [guid]::NewGuid().ToString('N')))).FullName
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::new(1700,550)
$graphics = [Drawing.Graphics]::FromImage($image)
$font = [Drawing.Font]::new("Microsoft YaHei",40)
$jpg = [IO.MemoryStream]::new()
try {
    $graphics.Clear([Drawing.Color]::White)
    $graphics.DrawString('六月报销清单',$font,[Drawing.Brushes]::Black,50,10)
    $labels = @('编号','项目','金额','0007','办公费','1280.50','0008','退款','-80.00')
    for ($i=0; $i -lt $labels.Count; $i++) {
        $graphics.DrawString($labels[$i], $font, [Drawing.Brushes]::Black, 50 + ($i%3)*520, 140 + [Math]::Floor($i/3)*120)
    }
    $image.Save($jpg, [Drawing.Imaging.ImageFormat]::Jpeg)
    $image.Save((Join-Path $root '扫描页.png'), [Drawing.Imaging.ImageFormat]::Png)
    $bytes = $jpg.ToArray()
} finally {
    $jpg.Dispose()
    $font.Dispose()
    $graphics.Dispose()
    $image.Dispose()
}

# Two pages. The first has a real text layer, the second contains just a scanned image.
$buf = [IO.MemoryStream]::new()
$offset = [Collections.Generic.List[long]]::new()
function Add-PdfFragment([string]$Value) {
    $data = [Text.Encoding]::ASCII.GetBytes($Value)
    $buf.Write($data,0,$data.Length)
}
function Add-PdfObject([string]$Value, [byte[]]$Payload) {
    $offset.Add($buf.Position)
    Add-PdfFragment "$($offset.Count) 0 obj$n"
    if ($null -eq $Payload) { Add-PdfFragment $Value }
    else {
        Add-PdfFragment "<< $Value /Length $($Payload.Length) >>$($n)stream$n"
        $buf.Write($Payload,0,$Payload.Length)
        Add-PdfFragment "$($n)endstream"
    }
    Add-PdfFragment "$($n)endobj$n"
}
$n = [char]10
Add-PdfFragment "%PDF-1.4$n"
Add-PdfObject '<< /Type /Catalog /Pages 2 0 R >>'
Add-PdfObject '<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>'
Add-PdfObject '<< /Type /Page /MediaBox [0 0 680 220] /Parent 2 0 R /Resources << /Font << /F 5 0 R >> >> /Contents 6 0 R >>'
Add-PdfObject '<< /Type /Page /MediaBox [0 0 680 220] /Parent 2 0 R /Resources << /XObject << /Img 8 0 R >> >> /Contents 7 0 R >>'
Add-PdfObject '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'
$text = 'BT /F 20 Tf 22 180 Td (Report) Tj ET BT /F 20 Tf 22 130 Td (ID) Tj ET BT /F 20 Tf 230 130 Td (Item) Tj ET BT /F 20 Tf 440 130 Td (Amount) Tj ET BT /F 20 Tf 22 80 Td (0005) Tj ET BT /F 20 Tf 230 80 Td (Taxi) Tj ET BT /F 20 Tf 440 80 Td (110.00) Tj ET'
Add-PdfObject '' ([Text.Encoding]::ASCII.GetBytes($text))
Add-PdfObject '' ([Text.Encoding]::ASCII.GetBytes('q 680 0 0 220 0 0 cm /Img Do Q'))
Add-PdfObject '/Type /XObject /Subtype /Image /Width 1700 /Height 550 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode' $bytes
$start = $buf.Position
Add-PdfFragment "xref$($n)0 9$($n)0000000000 65535 f $n"
foreach ($address in $offset) { Add-PdfFragment "$($address.ToString('D10')) 00000 n $n" }
Add-PdfFragment "trailer$($n)<< /Size 9 /Root 1 0 R >>$($n)startxref$($n)$start$($n)%%EOF"
$pdf = Join-Path $root '合成月报.pdf'
[IO.File]::WriteAllBytes($pdf, $buf.ToArray())
$buf.Dispose()

function Read-OfficePart([string]$Path,[string]$Part) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry($Part).Open())
        try { return [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $zip.Dispose() }
}
function Invoke-VisionCheck([string]$Action,[string]$InputFile) {
    $out = Join-Path $root $Action
    $req = @{ op='run'; action=$Action; files=@($InputFile); output=$out; options=@{language='auto'} }
    $response = ($req | ConvertTo-Json -Depth 5 -Compress) | & $Engine (Join-Path $root 'journal') | ConvertFrom-Json
    if (!$response.ok -or $response.result.added -lt 1) { throw ($response | ConvertTo-Json -Depth 6) }
    return $out
}
$previous = [Console]::OutputEncoding
try {
    $OutputEncoding = [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $excel = Invoke-VisionCheck 'pdfExcel' $pdf
    $sheet = Read-OfficePart (Get-ChildItem $excel -Filter '*.xlsx')[0].FullName 'xl/worksheets/sheet1.xml'
    $grid = $sheet.worksheet.sheetData.row
    if ($grid.Count -ne 8 -or $sheet.DocumentElement.InnerText -notmatch '文字层' -or $sheet.DocumentElement.InnerText -notmatch 'zh-Hans') { throw 'Layer selection or row count mismatch.' }
    if ($grid[6].c[6].is.t.InnerText -ne '0007' -or [decimal]$grid[6].c[8].v -ne 1280.50 -or [decimal]$grid[7].c[8].v -ne -80) { throw 'ID or monetary OCR mismatch. Inspect the original scan.' }
    $word = Invoke-VisionCheck 'pdfWord' $pdf
    $doc = Read-OfficePart (Get-ChildItem $word -Filter '*.docx')[0].FullName 'word/document.xml'
    if ($doc.GetElementsByTagName('w:tbl').Count -ne 2 -or $doc.GetElementsByTagName('w:br').Count -ne 1) { throw 'Missing editable table or page break.' }
    $png = Invoke-VisionCheck 'pdfImages' $pdf
    if (@(Get-ChildItem $png -Filter '*.png').Count -ne 2) { throw 'PNG count mismatch.' }
    $ocr = Invoke-VisionCheck 'ocr' (Join-Path $root '扫描页.png')
    if ((Get-Content (Get-ChildItem $ocr -Filter '*.txt')[0].FullName -Raw -Encoding UTF8) -notmatch '退款') { throw 'Chinese OCR failed.' }
    Write-Host "Vision smoke passed. Fixtures: $root"
} finally { [Console]::OutputEncoding = $previous }
