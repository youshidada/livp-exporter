$ErrorActionPreference = 'Stop'
$projectPath = Split-Path $PSScriptRoot -Parent
& (Join-Path $projectPath 'build.ps1')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$applicationPath = Join-Path $projectPath ((Split-Path $projectPath -Leaf) + '.exe')
$testExecutable = Join-Path $PSScriptRoot 'ExporterTests.exe'
& $compiler /nologo /target:exe /codepage:65001 /reference:System.dll /reference:System.Core.dll `
    /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
    "/reference:$applicationPath" "/out:$testExecutable" (Join-Path $PSScriptRoot 'ExporterTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
[System.IO.File]::Copy($applicationPath, (Join-Path $PSScriptRoot ([System.IO.Path]::GetFileName($applicationPath))), $true)
$fixturePath = Join-Path $PSScriptRoot ('artifacts\' + [Guid]::NewGuid().ToString('N'))
& $testExecutable $fixturePath
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
