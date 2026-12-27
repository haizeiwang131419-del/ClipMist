$ErrorActionPreference='Stop'
$buildFolder=Join-Path $PSScriptRoot "out"
$program=Join-Path $buildFolder 'ClipMist.exe'
if(!(Test-Path -LiteralPath $program)){throw 'New executable required'}
$check=Start-Process -FilePath $program -ArgumentList '--test' -WorkingDirectory $buildFolder -PassThru -WindowStyle Hidden
if(!$check.WaitForExit(16000)){throw "Test timed out"}
Get-Content -LiteralPath (Join-Path $buildFolder 'test-result.txt')
if($check.ExitCode -ne 0){throw "Interaction test failed"}
