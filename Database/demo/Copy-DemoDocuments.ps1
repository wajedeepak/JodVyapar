<#
    DEV / DEMO ONLY. Copies the sample PDF (files/demo-document.pdf, "DEMO DOCUMENT") to the private storage paths
    that DEMO_SeedSliceA.sql gives the demo verification documents, so the admin document viewer can open them.

    -RootPath: the API's PrivateFileStorage:RootPath. Default: %LOCALAPPDATA%\JodVyapar\private (the API's default).
    Safe to run again (files are overwritten).
#>
param(
    [string]$RootPath = (Join-Path $env:LOCALAPPDATA 'JodVyapar\private')
)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'files\demo-document.pdf'
$folder = Join-Path $RootPath 'verification\demo'
New-Item -ItemType Directory -Force -Path $folder | Out-Null

foreach ($n in 1..5) {
    Copy-Item -Path $source -Destination (Join-Path $folder "document-$n.pdf") -Force
}

Write-Host "Copied 5 demo documents to $folder"
