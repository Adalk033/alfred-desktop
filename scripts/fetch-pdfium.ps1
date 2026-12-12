#Requires -Version 5.1
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$root=Join-Path $repo 'out/pdfium'
$dll=Join-Path $root 'bin/pdfium.dll'
$dllHash='b9324fe77556753e24443b8ff1d03b39a3aa01ccd6e56e7debb82922438e8965'
$licenses = @(
    'LICENSE', 'licenses/libpng.txt', 'licenses/abseil.txt', 'licenses/lcms.txt',
    'licenses/freetype.txt', 'licenses/fast_float.txt', 'licenses/agg23.txt',
    'licenses/llvm-libc.txt', 'licenses/zlib.txt', 'licenses/icu.txt',
    'licenses/simdutf.txt', 'licenses/pdfium.txt', 'licenses/harfbuzz.txt',
    'licenses/libjpeg_turbo.md', 'licenses/libjpeg_turbo.ijg',
    'licenses/dragonbox-Apache2-LLVM.txt', 'licenses/highway.txt',
    'licenses/libopenjpeg.txt', 'licenses/dragonbox-Boost.txt'
)
function Test-PdfiumLicenses {
    foreach ($relative in $licenses) {
        $file = Get-Item -LiteralPath (Join-Path $root $relative) -ErrorAction SilentlyContinue
        if (!$file -or $file.PSIsContainer -or !$file.Length) { return $false }
    }
    return $true
}
$cached = Test-Path -LiteralPath $dll -PathType Leaf
if($cached){
    if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dllHash){throw 'Cached PDFium runtime differs from the preserved baseline.'}
    if (Test-PdfiumLicenses) { return }
}
New-Item -ItemType Directory -Force (Join-Path $repo 'out') | Out-Null
$archive=Join-Path $repo 'out/pdfium-win-x64.tgz'
$expected='836a77c9053f624839c66010cddea7b675628a36b8831d2330178bb169d241b6'
if (!(Test-Path -LiteralPath $archive -PathType Leaf) -or
    (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
    Invoke-WebRequest -Uri 'https://github.com/bblanchon/pdfium-binaries/releases/download/chromium%2F8179/pdfium-win-x64.tgz' -OutFile $archive
}
if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected){throw 'PDFium archive differs from the preserved baseline; no extraction performed.'}
New-Item -ItemType Directory -Force $root | Out-Null
# Repair a partial cache without replacing a verified DLL that may be in use.
$entries = if ($cached) { $licenses } else { @('bin/pdfium.dll') + $licenses }
& tar.exe -xzf $archive -C $root @entries
if($LASTEXITCODE -ne 0){throw 'PDFium extraction failed.'}
if(-not (Test-Path -LiteralPath (Join-Path $root 'bin/pdfium.dll'))){throw 'PDFium runtime missing.'}
if((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant() -ne $dllHash){throw 'PDFium runtime differs from the preserved baseline.'}
if (!(Test-PdfiumLicenses)) { throw 'PDFium license files missing or empty after extraction.' }
