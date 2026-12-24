$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $fileType = [Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
    $streamType = [Windows.Storage.Streams.IRandomAccessStreamWithContentType,Windows.Storage.Streams,ContentType=WindowsRuntime]
    $decoderType = [Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
    $bitmapType = [Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
    $engineType = [Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
    $resultType = [Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime]
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.IsGenericMethodDefinition -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
    function Await-Result($operation, $type) {
        $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation))
        $task.GetAwaiter().GetResult()
    }
    $engine = $engineType::TryCreateFromUserProfileLanguages()
    if (!$engine) { throw '请在 Windows 语言设置中安装文字识别语言包。' }
    $file = Await-Result ($fileType::GetFileFromPathAsync($env:CAPTURE_OCR_FILE)) $fileType
    $stream = Await-Result ($file.OpenReadAsync()) $streamType
    $decoder = Await-Result ($decoderType::CreateAsync($stream)) $decoderType
    $bitmap = Await-Result ($decoder.GetSoftwareBitmapAsync()) $bitmapType
    if ([Math]::Max($bitmap.PixelWidth,$bitmap.PixelHeight) -gt $engineType::MaxImageDimension) { throw '选区过大，请缩小后重试。' }
    $result = Await-Result ($engine.RecognizeAsync($bitmap)) $resultType
    foreach ($line in $result.Lines) {
        [Console]::WriteLine(($line.Text -replace '(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff])',''))
    }
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
