# Local development fixtures only. Keep pre-review metrics separate from answers supplied by this test.
param([Parameter(Mandatory)][string]$Engine, [string]$Scratch = [IO.Path]::GetTempPath(),
    [ValidateSet('auto','offline')][string]$Language = 'auto')
$ErrorActionPreference = 'Stop'
$Engine = (Get-Item -LiteralPath $Engine).FullName
$root = [IO.Directory]::CreateDirectory((Join-Path $Scratch ('vision-quality-' + [guid]::NewGuid().ToString('N')))).FullName
$OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Drawing
# All four tests share a synthetic template, so they do not constitute a held-out corpus.
$expected = [ordered]@{'0007'=1280.50D;'0008'=219.50D;'0009'=-80D;'0010'=80D}
function New-Scan([bool]$Faint) {
    $image = [Drawing.Bitmap]::new(1700,820)
    $graphics = [Drawing.Graphics]::FromImage($image)
    $font = [Drawing.Font]::new('Microsoft YaHei',40)
    $jpeg = [IO.MemoryStream]::new()
    try {
        $graphics.Clear([Drawing.Color]::White)
        $labels = @('编号','项目','金额','承前页','','1500.00','0009','退款','-80.00','0010','快递','80.00','本页小计','','0.00','合计','','1500.00')
        for ($i=0; $i -lt $labels.Count; $i++) {
            $x = 50 + ($i%3)*520
            $y = 35 + [Math]::Floor($i/3)*126
            if ($i -eq 8 -and $Faint) {
                $graphics.DrawString('-',$font,[Drawing.Brushes]::LightGray,$x,$y)
                $graphics.DrawString('80.00',$font,[Drawing.Brushes]::Black,$x+24,$y)
            } else { $graphics.DrawString($labels[$i],$font,[Drawing.Brushes]::Black,$x,$y) }
        }
        $image.Save($jpeg,[Drawing.Imaging.ImageFormat]::Jpeg)
        return ,$jpeg.ToArray()
    } finally { $jpeg.Dispose(); $font.Dispose(); $graphics.Dispose(); $image.Dispose() }
}
function New-MonthlyPdf([string]$Variant) {
    $buf = [IO.MemoryStream]::new()
    $offset = [Collections.Generic.List[long]]::new()
    $n = [char]10
    function Add-Fragment([string]$Value) {
        $data = [Text.Encoding]::ASCII.GetBytes($Value)
        $buf.Write($data,0,$data.Length)
    }
    function Add-Object([string]$Value, [byte[]]$Payload) {
        $offset.Add($buf.Position)
        Add-Fragment "$($offset.Count) 0 obj$n"
        if ($null -eq $Payload) { Add-Fragment $Value }
        else {
            Add-Fragment "<< $Value /Length $($Payload.Length) >>$($n)stream$n"
            $buf.Write($Payload,0,$Payload.Length)
            Add-Fragment "$($n)endstream"
        }
        Add-Fragment "$($n)endobj$n"
    }
    $native = $Variant -ne 'scan'
    $scanned = $Variant -in 'scan','mixed'
    $nativePage = '<< /Type /Page /MediaBox [0 0 680 328] /Parent 2 0 R /Resources << /Font << /F 5 0 R >> >> /Contents 6 0 R >>'
    $scanPage = '<< /Type /Page /MediaBox [0 0 680 328] /Parent 2 0 R /Resources << /XObject << /Img 8 0 R >> >> /Contents 7 0 R >>'
    $pages = if ($native -and $scanned) {'/Count 2 /Kids [3 0 R 4 0 R]'} else {'/Count 1 /Kids [3 0 R]'}
    Add-Fragment "%PDF-1.4$n"
    Add-Object '<< /Type /Catalog /Pages 2 0 R >>'
    Add-Object "<< /Type /Pages $pages >>"
    if ($native) { Add-Object $nativePage } else { Add-Object $scanPage }
    if ($native -and $scanned) { Add-Object $scanPage } else { Add-Object 'null' }
    Add-Object '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'
    $labels = @('Report','','','ID','Item','Amount','0007','Office','1,280.50','0008','Taxi','219.50','Subtotal','','1500.00')
    if ($Variant -eq 'complex') {
        $labels = @('Two groups','','','ID','Item','Amount','0007','','1,280.50','Subtotal','','1280.50','ID','Item','Amount','0008','Taxi','219.50')
    }
    $text = ''
    for ($i=0; $i -lt $labels.Count; $i++) {
        $x = 22 + ($i%3)*208
        $y = 285 - [Math]::Floor($i/3)*45
        if ($labels[$i]) { $text += "BT /F 20 Tf $x $y Td ($($labels[$i])) Tj ET " }
    }
    Add-Object '' ([Text.Encoding]::ASCII.GetBytes($text))
    if ($scanned) {
        Add-Object '' ([Text.Encoding]::ASCII.GetBytes('q 680 0 0 328 0 0 cm /Img Do Q'))
        Add-Object '/Type /XObject /Subtype /Image /Width 1700 /Height 820 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode' (New-Scan ($Variant -eq 'mixed'))
    }
    $start = $buf.Position
    Add-Fragment "xref$($n)0 $($offset.Count+1)$($n)0000000000 65535 f $n"
    foreach ($address in $offset) { Add-Fragment "$($address.ToString('D10')) 00000 n $n" }
    Add-Fragment "trailer$($n)<< /Size $($offset.Count+1) /Root 1 0 R >>$($n)startxref$($n)$start$($n)%%EOF"
    $pdf = Join-Path $root "$Variant.pdf"
    [IO.File]::WriteAllBytes($pdf,$buf.ToArray())
    $buf.Dispose()
    return $pdf
}
function Invoke-Conversion([string]$File, [string]$Action='pdfExcel',[hashtable]$Corrections=@{}) {
    $out = Join-Path $root ([IO.Path]::GetFileNameWithoutExtension($File) + '-' + $Action)
    $req = @{ op='run'; action=$Action; files=@($File); output=$out; options=@{language=$Language;rowEdits=$Corrections} }
    $raw = ($req | ConvertTo-Json -Depth 8 -Compress) | & $Engine (Join-Path $root 'journal')
    $response = $raw | ConvertFrom-Json
    if (!$response.ok -or !$response.result.items[0].file) { throw $raw }
    return $response.result
}
function Read-Part([string]$File,[string]$Name='xl/worksheets/sheet2.xml') {
    $zip = [IO.Compression.ZipFile]::OpenRead($File)
    try {
        $entry = [IO.StreamReader]::new($zip.GetEntry($Name).Open())
        try { return [xml]$entry.ReadToEnd() } finally { $entry.Dispose() }
    } finally { $zip.Dispose() }
}
function Get-Detail($Result) {
    $table = Read-Part (Join-Path $Result.output $Result.items[0].file)
    foreach ($row in ($table.worksheet.sheetData.row | Select-Object -Skip 1)) {
        $cells=@{}
        foreach ($c in $row.c) { $cells[$c.r -replace '\d',''] = $c }
        [pscustomobject]@{id=$cells.A.InnerText; amount=if ($cells.C.v) {[decimal]$cells.C.v} else {$null}
            reading=$cells.J.InnerText; status=$cells.D.InnerText; page=[int]$cells.E.v; row=[int]$cells.F.v; x=$cells.G.InnerText; y=$cells.H.InnerText}
    }
}
function Check-Word([string]$File) {
    $result = Invoke-Conversion $File 'pdfWord'
    $target = Join-Path $root '改后重开.docx'
    [IO.File]::Copy((Join-Path $result.output $result.items[0].file),$target)
    $doc = Read-Part $target 'word/document.xml'
    if ($doc.GetElementsByTagName('w:tbl').Count -lt 2 -or $doc.GetElementsByTagName('w:br').Count -ne 1) {throw 'Editable tables or page break missing'}
    foreach ($node in $doc.GetElementsByTagName('w:t')) {
        if ($node.InnerText -eq 'Report') { $node.InnerText='已核对月报' }
        if ($node.InnerText -eq 'Taxi') { $node.InnerText='交通费' }
    }
    foreach ($row in $doc.GetElementsByTagName('w:tr')) {
        $cells = $row.GetElementsByTagName('w:tc')
        if ($cells.Count -eq 3 -and $cells[0].InnerText -eq '0010') {
            $cells[1].GetElementsByTagName('w:t')[0].InnerText='快递费'
        }
    }
    $zip = [IO.Compression.ZipFile]::Open($target,[IO.Compression.ZipArchiveMode]::Update)
    try {
        $stream=$zip.GetEntry('word/document.xml').Open()
        try { $stream.SetLength(0); $doc.Save($stream) } finally { $stream.Dispose() }
    } finally { $zip.Dispose() }
    $roundtrip = (Read-Part $target 'word/document.xml').DocumentElement.InnerText
    if ($roundtrip -notmatch '已核对月报' -or $roundtrip -notmatch '交通费' -or $roundtrip -notmatch '快递费') {throw 'DOCX edits did not persist'}
}
$metrics = foreach ($variant in 'native','scan','complex','mixed') {
    $file = New-MonthlyPdf $variant
    $result = Invoke-Conversion $file
    $rows = @(Get-Detail $result)
    $keys = if ($variant -eq 'mixed') {$expected.Keys} elseif ($variant -eq 'scan') {'0009','0010'} else {'0007','0008'}
    if ($rows.Count -ne $keys.Count) { throw "$variant missing or extra details in $root" }
    $correct = 0; $auto = 0; $wrongPass = 0
    foreach ($key in $keys) {
        $row = $rows | Where-Object id -eq $key
        if ($null -eq $row -or $row.Count -gt 1) {throw "$variant missing or repeated $key"}
        $page = if ($variant -eq 'mixed' -and $key -in '0009','0010') {2} else {1}
        $ok = $row.page -eq $page -and $row.x -match '^\d+\.\d+,' -and $row.y -match '^\d+\.\d+,'
        $read = 0D
        $parsed = [decimal]::TryParse($row.reading,[Globalization.NumberStyles]::Number,[Globalization.CultureInfo]::InvariantCulture,[ref]$read)
        $correct += 1 + [int]($parsed -and $read -eq $expected[$key]) + [int]$ok
        if ($row.status -eq '文字层候选') {
            $auto++
            if (!$ok -or $row.amount -ne $expected[$key]) { $wrongPass++ }
        } elseif ($null -ne $row.amount) {throw 'An unreviewed amount could enter a SUM'}
        if (!$ok) {throw 'Source page or coordinates missing'}
    }
    if ($wrongPass) { throw "$variant released an incorrect value" }
    if ($variant -eq 'mixed') {
        $edits=@{}
        foreach ($item in $result.items | Where-Object { $_.rowId }) {
            $values = @{}
            foreach ($property in $item.values.psobject.Properties) { $values[$property.Name] = $property.Value }
            $id = $values['列 1']
            if ($item.page -eq 2 -and $item.key -match '第 1 行') { $values['列 1']='编号'; $values['列 2']='项目'; $values['列 3']='金额' }
            if ($id -in '0009','0010') {
                $values['列 3'] = $expected[$id].ToString('0.00',[Globalization.CultureInfo]::InvariantCulture)
                $values['列 2'] = if ($id -eq '0009') {'退款'} else {'快递'}
            }
            $edits[$item.rowId]=$values
        }
        $verified = Invoke-Conversion $file 'pdfExcel' $edits
        $final = @(Get-Detail $verified)
        $paid = ($final | Where-Object amount -gt 0 | Measure-Object amount -Sum).Sum
        $refund = -($final | Where-Object amount -lt 0 | Measure-Object amount -Sum).Sum
        if ($verified.status -ne 'done' -or $final.Count -ne 4 -or $paid -ne 1580 -or $refund -ne 80 -or ($paid-$refund) -ne 1500) { throw "Corrected detail failed in $root" }
        foreach ($entry in $final) { if ($entry.amount -ne $expected[$entry.id]) {throw 'Amount attributed to wrong ID'} }
        Write-Host "Checked mixed PDF: paid $paid, refund $refund, net $($paid-$refund)"
        Check-Word $file
    }
    [pscustomobject]@{variant=$variant;correctFields=$correct;totalFields=$keys.Count*3;autoRows=$auto;reviewRows=$keys.Count-$auto;wrongPass=$wrongPass}
}
$metrics | Export-Csv -LiteralPath (Join-Path $root 'metrics.csv') -Encoding UTF8
$metrics | Format-Table
Write-Host "Vision quality checks passed. Fixtures: $root"
