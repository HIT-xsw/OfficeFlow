$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Drawing
$r = $env:OFFICEFLOW_IMAGE | ConvertFrom-Json
$o = $r.options
$im = [Drawing.Image]::FromFile($r.source)
try {
    if ($im.PropertyIdList -contains 274) {
        $orientation=$im.GetPropertyItem(274).Value[0]
        $flip = @(0,0,4,2,6,5,1,7,3)[$orientation]
        if ($flip) { $im.RotateFlip([Drawing.RotateFlipType]$flip) }
    }
    if ($o.rotate -eq '90') { $im.RotateFlip(1) }
    if ($o.rotate -eq '180') { $im.RotateFlip(2) }
    if ($o.rotate -eq '270') { $im.RotateFlip(3) }
    $w = [int]$o.width
    $h = [int]$o.height
    $quality = [int]$o.quality
    if ($quality -lt 15 -or $quality -gt 100) { $quality=90 }
    if ($r.action -eq 'imageWatermark') { $w=$im.Width; $h=$im.Height }
    if ($r.action -eq 'photo') {
        if (!$w) { $w=295 }
        if (!$h) { $h=413 }
    }
    if (!$w -and !$h) { $w=$im.Width }
    if (!$h) { $h=[math]::Max(1,[math]::Round($im.Height*$w/$im.Width)) }
    if (!$w) { $w=[math]::Max(1,[math]::Round($im.Width*$h/$im.Height)) }
    if ($w -lt 1 -or $h -lt 1 -or $w -gt 15000 -or $h -gt 15000 -or $w*$h -gt 50000000) { throw "Invalid dimensions" }
    $out = [Drawing.Bitmap]::new($w,$h)
    $g=[Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
    if ([IO.Path]::GetExtension($r.output) -eq '.jpg') { $g.Clear($(if($o.background -match '^#[0-9a-f]{6}$'){[Drawing.ColorTranslator]::FromHtml($o.background)}else{[Drawing.Color]::White})) }
    $scale=[math]::Max($w/$im.Width,$h/$im.Height)
    if ($r.action -eq 'photo' -and [double]$o.zoom -ge 1 -and [double]$o.zoom -le 4) {$scale *= [double]$o.zoom}
    $dw=[int]($scale*$im.Width)
    $dh=[int]($scale*$im.Height)
    $cx=0.5; $cy=0.5
    if($r.action -eq 'photo'){
        if($null -ne $o.centerX){$cx=[math]::Min(1.0,[math]::Max(0.0,[double]$o.centerX/100))}
        if($null -ne $o.centerY){$cy=[math]::Min(1.0,[math]::Max(0.0,[double]$o.centerY/100))}
    }
    $g.DrawImage($im,[int](($w-$dw)*$cx),[int](($h-$dh)*$cy),$dw,$dh)
    if ($r.action -eq 'imageWatermark') {
        $alpha=if($o.watermarkOpacity){[Math]::Min(0.95, [Math]::Max(0.05,[double]$o.watermarkOpacity/100))}else{0.32}
        if($r.logo) {
            $logo=[Drawing.Image]::FromFile($r.logo)
            try {
                $matrix=[Drawing.Imaging.ColorMatrix]::new()
                $matrix.Matrix33=$alpha
                $style=[Drawing.Imaging.ImageAttributes]::new()
                $style.SetColorMatrix($matrix)
                $ratio=[math]::Min($w*0.24/$logo.Width,$h*0.2/$logo.Height)
                $lw=[int]($logo.Width*$ratio); $lh=[int]($logo.Height*$ratio)
                $dest=[Drawing.Rectangle]::new([int]($w*0.95-$lw),[int]($h*0.94-$lh),$lw,$lh)
                $g.DrawImage($logo,$dest,0,0,$logo.Width,$logo.Height,[Drawing.GraphicsUnit]::Pixel,$style)
                $style.Dispose()
            } finally { $logo.Dispose() }
        }
        if(![string]::IsNullOrWhiteSpace($o.text)){
        $font=[Drawing.Font]::new('Microsoft YaHei',[single][math]::Max(9,[math]::Min($w,$h)/25),[Drawing.GraphicsUnit]::Pixel)
        $brush=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb([int](255*$alpha),70,72,76))
        $size=$g.MeasureString($o.text,$font)
        $g.TranslateTransform($w/2,$h/2)
        $g.RotateTransform(-26)
        $n=[math]::Max($w,$h)
        for ($y=-$n; $y -lt $n; $y+=[math]::Max($n/13,$size.Height*3)){
            for ($x=-$n; $x -lt $n; $x+=[math]::Max($n/10,$size.Width*1.5)){
                $g.DrawString($o.text,$font,$brush,[single]$x,[single]$y)
            }
        }
        $brush.Dispose()
        $font.Dispose()
        }
    }
    $g.Dispose()
    if ($r.action -eq 'photo' -and $o.photoBackground -match '^#[0-9a-f]{6}$') {
        if ($w*$h -gt 4000000) { throw "Background replacement supports up to four million pixels" }
        Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Cutout.txt') -Raw)
        $tol=if($o.tolerance){[Math]::Max(10,[Math]::Min(150,[int]$o.tolerance))}else{55}
        $points=[Collections.Generic.List[int]]::new()
        foreach ($p in $o.brush) {
            $points.Add([int]([double]$p.x*$w));$points.Add([int]([double]$p.y*$h))
            $points.Add([int]([double]$p.r*$w));$points.Add([int]$p.erase)
        }
        [Cutout]::Fill($out,[Drawing.ColorTranslator]::FromHtml($o.photoBackground),$tol,$points.ToArray())
    }
    if ($r.action -eq 'photo') { $out.SetResolution(300,300) }
    if ($r.action -eq 'photo' -and $o.printSheet) {
        $cols=[int][Math]::Floor(1780/($w+10)); $rows=[int][Math]::Floor(1180/($h+10))
        if(!$cols -or !$rows -or $cols*$rows -gt 400){ throw 'Invalid print dimensions' }
        $sheet=[Drawing.Bitmap]::new(1800,1200)
        $sheet.SetResolution(300,300)
        $print=[Drawing.Graphics]::FromImage($sheet)
        $print.Clear([Drawing.Color]::White)
        for($iy=0;$iy -lt $rows;$iy++){
            for($ix=0;$ix -lt $cols;$ix++){
                $sx=[int]((1800-($w+10)*$cols)/2+5+($w+10)*$ix)
                $sy=[int]((1200-($h+10)*$rows)/2+5+($h+10)*$iy)
                $print.DrawImageUnscaled($out,$sx,$sy)
                $print.DrawRectangle([Drawing.Pens]::LightGray,$sx-1,$sy-1,$w+1,$h+1)
            }
        }
        $print.Dispose()
        $sheet.Save($r.output+'.print.jpg',[Drawing.Imaging.ImageFormat]::Jpeg)
        $sheet.Dispose()
    }
    $msg=""
    if ([IO.Path]::GetExtension($r.output) -eq '.png') {
        $out.Save($r.output,[Drawing.Imaging.ImageFormat]::Png)
    } else {
        $codec=[Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
        $min=[int]$o.minKB
        $max=[int]$o.maxKB
        $buffer=[IO.MemoryStream]::new()
        $params=[Drawing.Imaging.EncoderParameters]::new(1)
        for($q=$quality; $q -gt 5; $q-=3){
            $buffer.SetLength(0)
            $params.Param[0]=[Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality,[long]$q)
            $out.Save($buffer,$codec,$params)
            $params.Param[0].Dispose()
            if ($max -le 0 -or $buffer.Length -le $max*1024) {break}
        }
        [IO.File]::WriteAllBytes($r.output,$buffer.ToArray())
        if (($max -gt 0 -and $buffer.Length -gt $max*1024) -or $buffer.Length -lt $min*1024){$msg='SIZE '}
        $buffer.Dispose()
        $params.Dispose()
    }
    $out.Dispose()
    $verify=[Drawing.Image]::FromFile($r.output)
    try { Write-Output ("$msg{0} x {1} px / {2} KB" -f $verify.Width,$verify.Height,[math]::Round((Get-Item -LiteralPath $r.output).Length/1024,1)) }
    finally { $verify.Dispose() }
} finally { $im.Dispose() }
