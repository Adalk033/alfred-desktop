#Requires -Version 5.1
[CmdletBinding()]
param([string]$VisualStudioRoot='H:\ProgramData\Microsoft\Microsoft_Visual_Studio\18\Community',[switch]$NoRestore,[switch]$WithoutPdf)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
if(-not $WithoutPdf){& (Join-Path $PSScriptRoot 'fetch-pdfium.ps1')}
$shell=Join-Path $VisualStudioRoot 'Common7/Tools/Launch-VsDevShell.ps1'
if(-not (Test-Path -LiteralPath $shell)){throw 'Configure VisualStudioRoot for the installed toolchain.'}
& $shell -Arch amd64 -HostArch amd64 -SkipAutomaticLocation
$project=Join-Path $repo 'ui/Alfred.UI/Alfred.UI.csproj'
$arguments=@($project,'/m:1','/nr:false','/verbosity:minimal','/p:Configuration=Release','/p:Platform=x64','/p:RuntimeIdentifier=win-x64','/p:SelfContained=true','/p:WindowsAppSDKSelfContained=true')
if(-not $NoRestore){$arguments+='/restore'}
& MSBuild.exe @arguments
if($LASTEXITCODE -ne 0){throw "Desktop build failed: $LASTEXITCODE"}
