param([Parameter(Mandatory=$true)][string]$AppDir)
$ErrorActionPreference='Stop'
$bin=(Resolve-Path -LiteralPath $AppDir).Path
$case=Join-Path (Split-Path $PSScriptRoot) ('build\test-'+[Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($case) | Out-Null
$probe=Join-Path $bin 'StudioSmoke.exe'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 "/out:$probe" '/r:System.Windows.Forms.dll' '/r:System.Drawing.dll' '/r:System.IO.Compression.dll' '/r:System.IO.Compression.FileSystem.dll' "/r:$bin\Microsoft.Web.WebView2.Core.dll" "$PSScriptRoot\Smoke.cs"
if($LASTEXITCODE){throw 'Test compilation failed'}
$resultFile=Join-Path $case 'result.txt'
$p=Start-Process -FilePath $probe -ArgumentList ('"'+$resultFile+'"') -WindowStyle Hidden -PassThru
if(!$p.WaitForExit(90000)) {$p.Kill(); throw 'Test timeout'}
if(Test-Path -LiteralPath $resultFile){Get-Content -LiteralPath $resultFile}
if($p.ExitCode -ne 0){throw 'Runtime test failed'}
