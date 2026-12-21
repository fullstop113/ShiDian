param([switch]$Test)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
Add-Type -AssemblyName System.Drawing
$ico=Join-Path $PSScriptRoot 'app.ico'
$writer=[System.IO.BinaryWriter]::new([System.IO.File]::Create($ico))
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]5)
$offset=86
$images=@()
foreach ($size in 16,24,32,48,128) {
    $bitmap=[System.Drawing.Bitmap]::new($size,$size)
    $g=[System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform($size/128.0,$size/128.0)
    $path=[System.Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(2,2,56,56,180,90)
    $path.AddArc(70,2,56,56,270,90)
    $path.AddArc(70,70,56,56,0,90)
    $path.AddArc(2,70,56,56,90,90)
    $path.CloseFigure()
    $dark=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(22,31,43))
    $mint=[System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(133,232,200))
    $g.FillPath($dark,$path)
    $g.FillEllipse($mint,19,19,90,90)
    $g.FillEllipse($dark,30,30,68,68)
    $g.FillEllipse($mint,51,51,26,26)
    $g.FillEllipse($dark,76,10,42,42)
    $g.FillEllipse($mint,83,17,28,28)
    $stream=[System.IO.MemoryStream]::new()
    $bitmap.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
    $images+=,($stream.ToArray())
    $writer.Write([byte]$size)
    $writer.Write([byte]$size)
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$stream.Length)
    $writer.Write([int]$offset)
    $offset+=$stream.Length
    $stream.Dispose()
    $g.Dispose()
    $path.Dispose()
    $dark.Dispose()
    $mint.Dispose()
    $bitmap.Dispose()
}
foreach ($data in $images) { $writer.Write([byte[]]$data) }
$writer.Dispose()
$options=@('/nologo','/codepage:65001','/optimize+','/win32icon:app.ico','/win32manifest:app.manifest',
  '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Xaml.dll',
  "/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\PresentationCore.dll",
  '/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.Net.Http.dll',
  'App.cs','Version.cs','Startup.cs','Editor.cs','Theme.cs','Overlay.cs','Dialogs.cs','Model.cs','Planning.cs','Models.cs','Voice.cs','Audio.cs','Hotkeys.cs')
if ($Test) {
    & "$fx\csc.exe" '/target:exe' '/out:Tests.exe' '/main:ShiDian.Tests' @options 'Tests.cs'
    if($LASTEXITCODE -ne 0) {throw 'Test build failed'}
    & .\Tests.exe
    if($LASTEXITCODE -ne 0) {throw 'Tests failed'}
} else {
    $target=([char]0x65f6).ToString()+[char]0x70b9+'.exe'
    & "$fx\csc.exe" '/target:winexe' "/out:..\$target" @options
    if($LASTEXITCODE -ne 0) {throw 'Build failed'}
}


} finally { Pop-Location }
