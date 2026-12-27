# Windows PowerShell 5.1 host. The input is a private staged PDF, never the user's original.
param(
    [Parameter(Mandatory=$true)][string]$InputFile,
    [Parameter(Mandatory=$true)][string]$OutputFolder,
    [ValidateSet('preview','long','slide')][string]$Task,
    [int]$PageCount
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
Add-Type -AssemblyName System.Drawing
$storage = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$pdfType = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1
}
$asResult = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation' + [char]96 + '1' }
$asAction = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' }
function Wait-DocumentResult($Operation, [type]$Type) {
    $pending = $asResult.MakeGenericMethod($Type).Invoke($null, @($Operation))
    return $pending.GetAwaiter().GetResult()
}
$canvas = $null
$draw = $null
try {
    $file = Wait-DocumentResult ($storage::GetFileFromPathAsync($InputFile)) $storage
    $pdf = Wait-DocumentResult ($pdfType::LoadFromFileAsync($file)) $pdfType
    if ($pdf.PageCount -ne $PageCount) { throw 'MISSING_PAGES' }
    $folder = $OutputFolder
    $sizes = [Collections.Generic.List[object]]::new()
    $maxWidth = 0
    $height = 0
    $limit = if ($Task -eq 'preview') { 320.0 } elseif ($Task -eq 'long') { 1280.0 } else { 1920.0 }
    for ($i = 0; $i -lt $PageCount; $i++) {
        $page = $pdf.GetPage($i)
        try {
            $ratio = $limit / [Math]::Max($page.Size.Width, $page.Size.Height)
            $w = [int][Math]::Max(1.0, $page.Size.Width * $ratio)
            $h = [int][Math]::Max(1.0, $page.Size.Height * $ratio)
            $sizes.Add(@{width=$w; height=$h})
            $maxWidth = [Math]::Max($maxWidth,$w)
            $height += $h
        } finally { $page.Dispose() }
    }
    if ($Task -eq 'long') {
        if ($height -gt 30000 -or ($maxWidth * $height) -gt 38000000) { throw 'TOO_LONG' }
        $canvas = [Drawing.Bitmap]::new($maxWidth,$height,[Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $draw = [Drawing.Graphics]::FromImage($canvas)
        $draw.Clear([Drawing.Color]::White)
        $y = 0
    }
    for ($i = 0; $i -lt $PageCount; $i++) {
        $page = $pdf.GetPage($i)
        $stream = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]::new()
        try {
            $settings = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType=WindowsRuntime]::new()
            $settings.BitmapEncoderId = [Windows.Graphics.Imaging.BitmapEncoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]::PngEncoderId
            $settings.DestinationWidth = [uint32]$sizes[$i].width
            $settings.DestinationHeight = [uint32]$sizes[$i].height
            $pending = $asAction.Invoke($null, @($page.RenderToStreamAsync($stream, $settings)))
            $null = $pending.GetAwaiter().GetResult()
            $reader = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream.GetInputStreamAt(0))
            try {
                # WinRT may scale the decoded bitmap for the desktop's DPI. Use an explicit
                # pixel rectangle so that the next page never overlaps or clips this one.
                $image = [Drawing.Image]::FromStream($reader)
                $w = $sizes[$i].width
                $h = $sizes[$i].height
                try {
                    if ($Task -eq 'long') {
                        $rect = [Drawing.Rectangle]::new([int](($maxWidth-$w)/2),$y,$w,$h)
                        $draw.DrawImage($image,$rect)
                        $y += $h
                    } else {
                        $name = [IO.Path]::Combine($folder,([string]($i+1)+'.png'))
                        $scaled = [Drawing.Bitmap]::new($image,$w,$h)
                        try { $scaled.Save($name,[Drawing.Imaging.ImageFormat]::Png) }
                        finally { $scaled.Dispose() }
                    }
                } finally { $image.Dispose() }
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose(); $page.Dispose() }
    }
    if ($Task -eq 'long') {
        $draw.Dispose()
        $draw = $null
        $canvas.Save([IO.Path]::Combine($folder,'1.png'), [Drawing.Imaging.ImageFormat]::Png)
    }
} catch {
    [Console]::Error.WriteLine($_.Exception.Message + ' [line ' + $_.InvocationInfo.ScriptLineNumber + ']')
    exit 1
} finally {
    if ($draw) { $draw.Dispose() }
    if ($canvas) { $canvas.Dispose() }
}
