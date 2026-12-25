# Builds Whip.exe with the C# compiler included in Windows.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = '/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Core.dll'
New-Item -ItemType Directory -Force out | Out-Null
& $csc /nologo /codepage:65001 /optimize+ /target:exe /define:DEV $refs /out:out\WhipDev.exe Whip.cs Dev.cs
if ($LASTEXITCODE) { throw 'dev build failed' }
& .\out\WhipDev.exe icon out\whip.ico
if ($LASTEXITCODE) { throw 'icon failed' }
& $csc /nologo /codepage:65001 /optimize+ /target:winexe $refs /win32icon:out\whip.ico /win32manifest:app.manifest /out:out\Whip.exe Whip.cs
if ($LASTEXITCODE) { throw 'build failed' }
Get-Item out\Whip.exe | Select-Object FullName, Length
