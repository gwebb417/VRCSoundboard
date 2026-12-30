param([string]$Out = "$PSScriptRoot\..\VRCSoundboard.exe")
# Builds ..\VRCSoundboard.exe with the C# compiler that ships with Windows. Exit the app first.
$ErrorActionPreference = 'Stop'
$ico = Join-Path $PSScriptRoot 'app.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $b = [Drawing.Bitmap]::new(64, 64); $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
    $g.FillEllipse([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(24, 110, 160)), 1, 1, 62, 62)
    $w = [Drawing.Brushes]::White
    $g.FillPolygon($w, [Drawing.Point[]]@([Drawing.Point]::new(14,25),[Drawing.Point]::new(22,25),[Drawing.Point]::new(34,14),[Drawing.Point]::new(34,50),[Drawing.Point]::new(22,39),[Drawing.Point]::new(14,39)))
    $p = [Drawing.Pen]::new([Drawing.Color]::White, 4); $g.DrawArc($p, 32, 23, 12, 18, -60, 120); $g.DrawArc($p, 32, 15, 22, 34, -60, 120); $g.Dispose()
    $m = [IO.MemoryStream]::new(); $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $png = $m.ToArray()
    $f = [IO.BinaryWriter]::new([IO.File]::Create($ico))
    $f.Write([uint16]0); $f.Write([uint16]1); $f.Write([uint16]1); $f.Write([byte]64); $f.Write([byte]64); $f.Write([uint16]0); $f.Write([uint16]1); $f.Write([uint16]32); $f.Write([uint32]$png.Length); $f.Write([uint32]22); $f.Write($png); $f.Close()
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /win32manifest:"$PSScriptRoot\app.manifest" /win32icon:"$ico" /out:"$Out" /r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Xml.dll /r:"$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\System.Speech.dll" "$PSScriptRoot\*.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
'Built OK'
