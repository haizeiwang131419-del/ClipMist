$ErrorActionPreference='Stop'
$work=Join-Path $PSScriptRoot "out"
$net=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'

[void][IO.Directory]::CreateDirectory($work)
Add-Type -AssemblyName System.Drawing
$bm=[Drawing.Bitmap]::new(64,64)
$g=[Drawing.Graphics]::FromImage($bm)
$g.SmoothingMode='AntiAlias'
$bg=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,64,64),[Drawing.Color]::FromArgb(80,180,255),[Drawing.Color]::FromArgb(0,94,245),90.0)
function Draw-ClipRoundBox($x,$y,$w,$h,$d,$pen){
 $path=[Drawing.Drawing2D.GraphicsPath]::new()
 $path.AddArc($x,$y,$d,$d,180,90)
 $path.AddArc(($x+$w-$d),$y,$d,$d,270,90)
 $path.AddArc(($x+$w-$d),($y+$h-$d),$d,$d,0,90)
 $path.AddArc($x,($y+$h-$d),$d,$d,90,90)
 $path.CloseFigure()
 $g.FillPath($bg,$path)
 if($pen){$g.DrawPath($pen,$path)}
 $path.Dispose()
}
$pen=[Drawing.Pen]::new([Drawing.Color]::White,3.6)
Draw-ClipRoundBox 1 1 62 62 28 $null
Draw-ClipRoundBox 14 12 25 31 9 $pen
Draw-ClipRoundBox 25 21 25 31 9 $pen
$file=[IO.File]::Create("$work/ClipMist.ico")
[Drawing.Icon]::FromHandle($bm.GetHicon()).Save($file)
$file.Close()
$g.Dispose()
$bm.Dispose()
Push-Location -LiteralPath $PSScriptRoot
try{
 & "$net/csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$work\ClipMist.exe" "/win32icon:$work\ClipMist.ico" "/r:$net\WPF\PresentationFramework.dll" "/r:$net\WPF\WindowsBase.dll" "/r:$net\WPF\PresentationCore.dll" /r:System.Xaml.dll /r:System.Core.dll /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /resource:Theme.xaml,Theme.xaml /resource:Window.xaml,Window.xaml Program.cs Items.cs Windows.cs Tests.cs Reader.cs Selection.cs RichCopy.cs Mixed.cs Publish.cs
 if($LASTEXITCODE -ne 0){throw 'Compile failed'}
}finally{Pop-Location}
& "$PSScriptRoot/check.ps1"
