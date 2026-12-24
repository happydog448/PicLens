param([string]$Output = "PicLens.exe")
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /target:winexe /optimize+ /unsafe "/out:$Output" /win32manifest:PicLens.manifest /win32icon:PicLens.ico /resource:PicLens.ico,PicLens.ico /resource:ocr.ps1,ocr.ps1 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll PicLens.cs Shortcuts.cs ClipboardHistory.cs ImageTools.cs Skin.cs StudioControls.cs ScreenRecording.cs RecordedInput.cs RecordingAudio.cs MediaWriter.cs RecordingWindow.cs TextTranslation.cs CaptureTranslationWindow.cs
    if ($LASTEXITCODE) { throw 'Build failed' }
} finally { Pop-Location }









