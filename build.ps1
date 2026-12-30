$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The 64-bit .NET Framework C# compiler was not found.' }

$sources = @('Program.cs', 'PlayerWindow.cs', 'Timeline.cs', 'VlcPlayer.cs', 'VideoLibrary.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$manifest = Join-Path $PSScriptRoot 'Player.manifest'
$output = Join-Path $PSScriptRoot 'LocalVideoPlayer.exe'
& $compiler /nologo /warnaserror+ /optimize+ /target:winexe /platform:x64 /codepage:65001 `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll "/win32manifest:$manifest" "/out:$output" @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
Write-Output $output
