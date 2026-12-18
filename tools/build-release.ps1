<#
.SYNOPSIS
Builds the package of one platform to upload to the Microsoft Store.

.DESCRIPTION
The package isn't signed, so it can't be installed as it is: the Store signs it. Run by .github/workflows/release.yml.

.EXAMPLE
tools/build-release.ps1 -Version 1.1.0 -Platform x64 -Output out
#>
param(
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [Parameter(Mandatory)] [ValidateSet('x64', 'ARM64')] [string] $Platform,
    [Parameter(Mandatory)] [string] $Output
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$project = Join-Path $PSScriptRoot '..\Simplenote.WinUI'
$manifestPath = Join-Path $project 'Package.appxmanifest'
$arch = $Platform.ToLowerInvariant()

$Output = (New-Item -ItemType Directory -Force $Output).FullName
$work = Join-Path ([IO.Path]::GetTempPath()) "fluentnote-release-$PID-$arch"
$original = [IO.File]::ReadAllBytes($manifestPath)
try {
    # The Store keeps the fourth part of the version for itself: it has to be 0.
    $text = [IO.File]::ReadAllText($manifestPath)
    [IO.File]::WriteAllText($manifestPath, [regex]::Replace($text, '(<Identity[^>]*?\sVersion=")[^"]*', "`${1}$Version.0"))

    # Symbol packages need a tool that only comes with Visual Studio.
    dotnet build (Join-Path $project 'Simplenote.WinUI.csproj') -c Release "-p:Platform=$Platform" "-p:RuntimeIdentifier=win-$arch" `
        -p:GenerateAppxPackageOnBuild=true -p:UapAppxPackageBuildMode=SideloadOnly -p:AppxBundle=Never `
        -p:AppxSymbolPackageEnabled=false -p:AppxPackageSigningEnabled=false "-p:AppxPackageDir=$work\" | Out-Host

    $app = @(Get-ChildItem $work -Recurse -Filter *.msix | Where-Object FullName -NotMatch '\\Dependencies\\')
    if ($app.Count -ne 1) {
        throw "Expected one package in $work, found: $($app.FullName -join ', ')"
    }

    Copy-Item $app[0] (Join-Path $Output "FluentNote-$Version-$arch.msix")
}
finally {
    [IO.File]::WriteAllBytes($manifestPath, $original)
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
