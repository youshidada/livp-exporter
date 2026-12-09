$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler was not found.' }
$sourcePath = Join-Path $PSScriptRoot 'VideoExporter.cs'
$manifestPath = Join-Path $PSScriptRoot 'app.manifest'
$outputPath = Join-Path $PSScriptRoot ((Split-Path $PSScriptRoot -Leaf) + '.exe')
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
    /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll "/win32manifest:$manifestPath" "/out:$outputPath" $sourcePath
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Output $outputPath
