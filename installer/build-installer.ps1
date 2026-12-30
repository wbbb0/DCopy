[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('x64')]
    [string]$Platform = 'x64',

    [string]$RuntimeIdentifier = 'win-x64',
    [ValidatePattern('^[A-Fa-f0-9]{40}$')]
    [string]$SigningThumbprint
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
if ($SigningThumbprint) {
    $installerDir = Join-Path $installerDir 'signed'
    $publishDir = Join-Path $artifacts "signed-publish\$RuntimeIdentifier"
    $signTool = Get-ChildItem "$([Environment]::GetFolderPath('ProgramFilesX86'))\Windows Kits\10\bin\*\x64\signtool.exe" |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (!$signTool) { throw 'Windows SDK SignTool missing.' }
}

function Invoke-CodeSigning([string]$Path) {
    & $signTool sign /sha1 $SigningThumbprint /fd SHA256 $Path
    if ($LASTEXITCODE -ne 0) { throw "Signing failed: $Path" }
}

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
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$defines = @()
if ($SigningThumbprint) {
    $cert = Get-Item "Cert:\CurrentUser\My\$SigningThumbprint"
    if ($cert.Subject -ne 'CN=DCopy Local Test') { throw 'Unexpected DCopy identity publisher.' }
    $defines += "/DCertData=$([Convert]::ToBase64String($cert.RawData))"
    & "$PSScriptRoot\shell\build.ps1" $publishDir $version (Split-Path $signTool) $cert
    foreach ($file in 'DCopy.exe','DCopy.Shell.dll','DCopy.msix') {
        Invoke-CodeSigning (Join-Path $publishDir $file)
    }
    $defines += "/DSigner=$SigningThumbprint"
}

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
    @defines `
    "/DSourceDir=$publishDir" `
    "/DOutputDir=$installerDir" `
    "/DAppVersion=$version" `
    $innoScript
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
if ($SigningThumbprint) { Invoke-CodeSigning (Join-Path $installerDir "DCopy-Setup-$version-win-x64.exe") }

Write-Host "Installer output: $installerDir"
