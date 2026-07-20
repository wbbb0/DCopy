[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('x64')]
    [string]$Platform = 'x64',

    [string]$RuntimeIdentifier = 'win-x64'
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'directory-copy.csproj'
$artifacts = Join-Path $repoRoot 'artifacts'
$publishDir = Join-Path $artifacts "publish\$RuntimeIdentifier"
$installerDir = Join-Path $artifacts 'installer'
$innoScript = Join-Path $PSScriptRoot 'DCopy.iss'

[xml]$projectXml = Get-Content -LiteralPath $project
$versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    throw "Project version was not found in $project."
}
$version = $versionNode.InnerText

New-Item -ItemType Directory -Path $publishDir, $installerDir -Force | Out-Null

dotnet publish $project `
    -c $Configuration `
    -p:Platform=$Platform `
    -r $RuntimeIdentifier `
    --self-contained true `
    -p:WindowsAppSDKSelfContained=true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $publishDir

function Find-InnoCompiler {
    if ($env:ISCC_PATH -and (Test-Path -LiteralPath $env:ISCC_PATH)) {
        return $env:ISCC_PATH
    }

    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command -and $command.Source -and (Test-Path -LiteralPath $command.Source)) {
        return $command.Source
    }

    $localAppData = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    $programFiles = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
    $programFilesX86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $candidates = @(
        (Join-Path $localAppData 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path $programFilesX86 'Inno Setup 6\ISCC.exe'),
        (Join-Path $programFiles 'Inno Setup 6\ISCC.exe')
    )

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }

    throw 'Inno Setup compiler was not found. Install Inno Setup 6 or set ISCC_PATH to ISCC.exe.'
}

$iscc = Find-InnoCompiler
& $iscc `
    "/DSourceDir=$publishDir" `
    "/DOutputDir=$installerDir" `
    "/DAppVersion=$version" `
    $innoScript

Write-Host "Installer output: $installerDir"
