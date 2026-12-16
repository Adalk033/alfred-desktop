#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$VisualStudioRoot='H:\ProgramData\Microsoft\Microsoft_Visual_Studio\18\Community',
    [string]$InnoCompiler,
    [switch]$NoRestore,
    [switch]$SkipBuild
)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'installer-common.ps1')
$compiler=Find-InnoCompiler $repo $InnoCompiler
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'build-desktop.ps1') -VisualStudioRoot $VisualStudioRoot -NoRestore:$NoRestore }
$project=[xml](Get-Content -LiteralPath (Join-Path $repo 'ui/Alfred.UI/Alfred.UI.csproj') -Raw)
$framework=$project.SelectSingleNode('/Project/PropertyGroup/TargetFramework').InnerText.Trim()
$version=$project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
if (-not $version -or -not $framework) { throw 'No se pudo leer la versión/framework de Desktop.' }
$source=Join-Path $repo "ui/Alfred.UI/bin/x64/Release/$framework/win-x64"
foreach ($name in 'Alfred.Desktop.exe','Alfred.Desktop.dll','Alfred.Desktop.pri','coreclr.dll','Microsoft.UI.Xaml.dll','pdfium.dll','third-party/pdfium/LICENSE') {
    if (-not (Test-Path -LiteralPath (Join-Path $source $name) -PathType Leaf)) { throw "Falta componente de Desktop: $name" }
}
if (Test-Path -LiteralPath (Join-Path $source 'alfred.exe')) { throw 'La salida contiene un backend embebido inesperado.' }
$runtime=Get-Content -LiteralPath (Join-Path $source 'Alfred.Desktop.runtimeconfig.json') -Raw | ConvertFrom-Json
if (-not $runtime.runtimeOptions.PSObject.Properties['includedFrameworks']) { throw 'El build de Desktop debe ser self-contained.' }
$stamp=(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6)
$output=Join-Path $repo "out/installers/$stamp"
$payload=Join-Path $output 'payload'
New-Item -ItemType Directory -Path $payload -Force | Out-Null
# Local QA hosts can share the build directory; never distribute them or their
# runtime/dependency companions as application payload.
foreach ($file in Get-ChildItem -LiteralPath $source -Recurse -File | Where-Object {
    $_.Extension -ne '.pdb' -and $_.Name -notmatch '^Alfred\.(KeysQA|VisualQA|HybridQA)\.'
}) {
    $target=Join-Path $payload $file.FullName.Substring($source.Length+1)
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $target
}
Add-VcRuntime $VisualStudioRoot $payload
$thirdParty=Join-Path $payload 'third-party'
$assets=Get-Content -LiteralPath (Join-Path $repo 'ui/Alfred.UI/obj/project.assets.json') -Raw | ConvertFrom-Json
foreach ($library in $assets.libraries.PSObject.Properties) {
    if ($library.Value.type -ne 'package') { continue }
    foreach ($packageFolder in $assets.packageFolders.PSObject.Properties.Name) {
        $packageRoot=Join-Path $packageFolder $library.Value.path
        if (-not (Test-Path -LiteralPath $packageRoot)) { continue }
        foreach ($relative in $library.Value.files | Where-Object { $_ -match '(?i)(^|/)(license|notice|third-party-notices)(\.|$)' }) {
            $target=Join-Path $thirdParty "nuget/$($library.Value.path)/$relative"
            New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
            Copy-Item -LiteralPath (Join-Path $packageRoot $relative) -Destination $target
        }
        break
    }
}
$runtimeVersion=($runtime.runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App').version
$runtimeFolder=$null
foreach ($packageFolder in $assets.packageFolders.PSObject.Properties.Name) {
    $candidate=Join-Path $packageFolder "microsoft.netcore.app.runtime.win-x64/$runtimeVersion"
    if (Test-Path -LiteralPath $candidate) { $runtimeFolder=$candidate; break }
}
if (-not $runtimeFolder) { throw 'Faltan las licencias del runtime .NET autocontenido.' }
New-Item -ItemType Directory -Path (Join-Path $thirdParty 'dotnet') -Force | Out-Null
foreach ($name in 'LICENSE.TXT','THIRD-PARTY-NOTICES.TXT') {
    Copy-Item -LiteralPath (Join-Path $runtimeFolder $name) -Destination (Join-Path $thirdParty 'dotnet')
}
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE.txt') -Destination $payload
Copy-Item -LiteralPath (Join-Path $repo 'installer/THIRD_PARTY_NOTICES.txt') -Destination $payload
Copy-Item -LiteralPath (Join-Path $repo 'docs/INSTALLATION.md') -Destination (Join-Path $payload 'PRIMEROS-PASOS.txt')
Write-PayloadManifest $repo $payload 'Alfred Desktop' $version @{ framework=$framework; self_contained=$true; embedded_server=$false }
Invoke-SetupCompiler $compiler (Join-Path $repo 'installer/alfred-desktop.iss') $payload $output "Alfred-Desktop-v$version-win-x64-setup" $version
