#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$VisualStudioRoot='H:\ProgramData\Microsoft\Microsoft_Visual_Studio\18\Community',
    [string]$InnoCompiler,
    [switch]$NoRestore,
    [switch]$SkipBuild
)
& (Join-Path $PSScriptRoot 'scripts/build-installer.ps1') @PSBoundParameters
