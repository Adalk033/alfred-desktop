#Requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$root=Join-Path $repo 'out/pdfium'
$dll=Join-Path $root 'bin/pdfium.dll'
$dllHash='b9324fe77556753e24443b8ff1d03b39a3aa01ccd6e56e7debb82922438e8965'
if(Test-Path -LiteralPath $dll){
    if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dllHash){throw 'Cached PDFium runtime differs from the preserved baseline.'}
    return
}
New-Item -ItemType Directory -Force (Join-Path $repo 'out') | Out-Null
$archive=Join-Path $repo 'out/pdfium-win-x64.tgz'
Invoke-WebRequest -Uri 'https://github.com/bblanchon/pdfium-binaries/releases/download/chromium%2F8179/pdfium-win-x64.tgz' -OutFile $archive
$expected='836a77c9053f624839c66010cddea7b675628a36b8831d2330178bb169d241b6'
if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected){throw 'PDFium archive differs from the preserved baseline; no extraction performed.'}
New-Item -ItemType Directory -Force $root | Out-Null
& tar.exe -xzf $archive -C $root
if($LASTEXITCODE -ne 0){throw 'PDFium extraction failed.'}
if(-not (Test-Path -LiteralPath (Join-Path $root 'bin/pdfium.dll'))){throw 'PDFium runtime missing.'}
if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dllHash){throw 'PDFium runtime differs from the preserved baseline.'}
