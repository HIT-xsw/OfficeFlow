# Windows PowerShell 5.1 host for WinRT. No network calls, profiles or user-supplied commands.
param(
    [Parameter(Mandatory=$true)][string]$InputFile,
    [ValidateSet('ocr','png')][string]$Task = 'ocr',
    [ValidateSet('auto','zh','en')][string]$Language = 'auto',
    [string]$Pages = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Runtime.WindowsRuntime

$storageFile = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
$streamType = [Windows.Storage.Streams.IRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]
$pdfType = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]
$decoderType = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$bitmapType = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
$methods = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1
}
$asResult = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation' + [char]96 + '1' }
$asAction = $methods | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' }

function Wait-VisionOperation($Operation, [type]$ResultType) {
    $pending = $asResult.MakeGenericMethod($ResultType).Invoke($null, @($Operation))
    return $pending.GetAwaiter().GetResult()
}
function Write-VisionPage($Stream, [int]$Number) {
    $Stream.Seek(0)
    if ($Task -eq 'png') {
        $reader = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($Stream.GetInputStreamAt(0))
        $buffer = [System.IO.MemoryStream]::new()
        try {
            $reader.CopyTo($buffer)
            [Console]::WriteLine([string]$Number + ':' + [Convert]::ToBase64String($buffer.GetBuffer(), 0, [int]$buffer.Length))
        } finally { $buffer.Dispose(); $reader.Dispose() }
        return
    }
    $decoder = Wait-VisionOperation ($decoderType::CreateAsync($Stream)) $decoderType
    $scale = [Math]::Min(1.0, 3400.0 / [Math]::Max($decoder.PixelWidth, $decoder.PixelHeight))
    $transform = [Windows.Graphics.Imaging.BitmapTransform, Windows.Graphics.Imaging, ContentType=WindowsRuntime]::new()
    $transform.ScaledWidth = [uint32][Math]::Max(1.0, $decoder.PixelWidth * $scale)
    $transform.ScaledHeight = [uint32][Math]::Max(1.0, $decoder.PixelHeight * $scale)
    $bitmapOp = $decoder.GetSoftwareBitmapAsync(
        [Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8,
        [Windows.Graphics.Imaging.BitmapAlphaMode]::Premultiplied, $transform,
        [Windows.Graphics.Imaging.ExifOrientationMode]::RespectExifOrientation,
        [Windows.Graphics.Imaging.ColorManagementMode]::DoNotColorManage)
    $bitmap = Wait-VisionOperation $bitmapOp $bitmapType
    try {
        $result = Wait-VisionOperation ($engine.RecognizeAsync($bitmap)) $ocrResult
        $line = 0
        $words = @(foreach ($row in $result.Lines) {
            $line++
            foreach ($word in $row.Words) {
                $rect = $word.BoundingRect
                [ordered]@{Text=$word.Text; X=$rect.X; Y=$rect.Y; W=$rect.Width; H=$rect.Height; Line=$line}
            }
        })
        # The Chinese recognizer can render a decimal point as a middle dot or a minus as a Han character.
        # Keep the original words and a second, independent reading of numeric tokens for comparison.
        $numbers = @(if ($numericEngine -and ($result.Text -match '[0-9]')) {
            $secondary = Wait-VisionOperation ($numericEngine.RecognizeAsync($bitmap)) $ocrResult
            foreach ($row in $secondary.Lines) {
                foreach ($word in $row.Words) {
                    if ($word.Text -match '^[+-]?[0-9][0-9,.]*$') {
                        $rect = $word.BoundingRect
                        [ordered]@{Text=$word.Text; X=$rect.X; Y=$rect.Y; W=$rect.Width; H=$rect.Height; Line=0}
                    }
                }
            }
        })
        $record = [ordered]@{
            Number=$Number; Width=$bitmap.PixelWidth; Height=$bitmap.PixelHeight
            Language=$engine.RecognizerLanguage.LanguageTag; Words=$words; Numbers=$numbers
        }
        [Console]::WriteLine((ConvertTo-Json -InputObject $record -Depth 5 -Compress))
    } finally { $bitmap.Dispose() }
}

try {
    if ($Task -eq 'ocr') {
        $ocr = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime]
        $ocrResult = [Windows.Media.Ocr.OcrResult, Windows.Foundation, ContentType=WindowsRuntime]
        $available = @($ocr::AvailableRecognizerLanguages)
        $choice = $available | Where-Object { $_.LanguageTag -like 'zh-Hans*' } | Select-Object -First 1
        if ($Language -eq 'en' -or ($Language -eq 'auto' -and !$choice)) {
            $choice = $available | Where-Object { $_.LanguageTag -like 'en-*' } | Select-Object -First 1
        }
        if (!$choice) { throw 'OCR_LANGUAGE_UNAVAILABLE' }
        $engine = $ocr::TryCreateFromLanguage($choice)
        if (!$engine) { throw 'OCR_LANGUAGE_UNAVAILABLE' }
        $numericEngine = $null
        if ($Language -eq 'auto' -and $choice.LanguageTag -like 'zh-*') {
            $english = $available | Where-Object { $_.LanguageTag -like 'en-*' } | Select-Object -First 1
            if ($english) { $numericEngine = $ocr::TryCreateFromLanguage($english) }
        }
    }

    $file = Wait-VisionOperation ($storageFile::GetFileFromPathAsync($InputFile)) $storageFile
    if ([IO.Path]::GetExtension($InputFile) -eq '.pdf') {
        $document = Wait-VisionOperation ($pdfType::LoadFromFileAsync($file)) $pdfType
        if ($document.PageCount -gt 500) { throw 'TOO_MANY_PAGES' }
        $selected = @{}
        if ($Pages) { foreach ($n in $Pages.Split(',')) { $selected[[int]$n] = $true } }
        for ($i = 0; $i -lt $document.PageCount; $i++) {
            if ($selected.Count -gt 0 -and !$selected.ContainsKey($i + 1)) { continue }
            $page = $document.GetPage($i)
            $stream = [Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]::new()
            try {
                $render = [Windows.Data.Pdf.PdfPageRenderOptions, Windows.Data.Pdf, ContentType=WindowsRuntime]::new()
                $render.BitmapEncoderId = [Windows.Graphics.Imaging.BitmapEncoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]::PngEncoderId
                $factor = [Math]::Min(2.5, 3400.0 / [Math]::Max($page.Size.Width, $page.Size.Height))
                $render.DestinationWidth = [uint32][Math]::Max(1.0, $page.Size.Width * $factor)
                $render.DestinationHeight = [uint32][Math]::Max(1.0, $page.Size.Height * $factor)
                $pending = $asAction.Invoke($null, @($page.RenderToStreamAsync($stream, $render)))
                $null = $pending.GetAwaiter().GetResult()
                Write-VisionPage $stream ($i + 1)
            } finally { $stream.Dispose(); $page.Dispose() }
        }
    } else {
        $reader = Wait-VisionOperation ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) $streamType
        try { Write-VisionPage $reader 1 } finally { $reader.Dispose() }
    }
} catch {
    [Console]::Error.WriteLine($_.Exception.Message + ' [line ' + $_.InvocationInfo.ScriptLineNumber + ']')
    exit 1
}
