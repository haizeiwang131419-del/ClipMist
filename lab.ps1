$ErrorActionPreference='Stop'
$work=Join-Path $PSScriptRoot "out"
$net=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'

[void][IO.Directory]::CreateDirectory($work)
Push-Location -LiteralPath $PSScriptRoot
try{
 & "$net/csc.exe" /nologo /target:exe /main:Runner /define:LAB /platform:x64 /optimize+ /codepage:65001 "/out:$work\ClipLab.exe" "/r:$net\WPF\PresentationFramework.dll" "/r:$net\WPF\WindowsBase.dll" "/r:$net\WPF\PresentationCore.dll" /r:System.Xaml.dll /r:System.Core.dll /r:System.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /resource:Theme.xaml,Theme.xaml /resource:Window.xaml,Window.xaml *.cs
 if($LASTEXITCODE -ne 0){throw 'Compile failed'}
 $p=Start-Process -FilePath "$work\ClipLab.exe" -WorkingDirectory $work -PassThru -WindowStyle Hidden
 if(!$p.WaitForExit(40000)){throw 'Lab timeout'}
 Get-Content "$work/lab.log"
 if($p.ExitCode -ne 0){throw "Lab failed"}
}finally{Pop-Location}
