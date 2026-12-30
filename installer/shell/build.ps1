param($Destination, $Version, $Sdk, $Certificate)
$ErrorActionPreference = 'Stop'
$stage = Join-Path (Split-Path $Destination) 'identity'
New-Item -ItemType Directory -Force "$stage\Assets" | Out-Null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -property installationPath
if (!$vs) { throw 'Visual Studio C++ tools required.' }
$vc = Get-ChildItem "$vs\VC\Tools\MSVC\*" -Directory | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
$kit = Split-Path (Split-Path (Split-Path $Sdk))
$sdkVersion = Split-Path (Split-Path $Sdk) -Leaf
$compiler = "$vc\bin\Hostx64\x64\cl.exe"
$oneCore = "$vc\lib\onecore\x64"
if (!(Test-Path "$vc\include\excpt.h")) {
    $vc = "$PSScriptRoot\..\..\artifacts\vc\Contents\VC\Tools\MSVC\$(Split-Path $vc -Leaf)"
}
$env:INCLUDE = "$vc\include;$kit\Include\$sdkVersion\um;$kit\Include\$sdkVersion\shared;$kit\Include\$sdkVersion\ucrt;$kit\Include\$sdkVersion\winrt"
$env:LIB = "$vc\lib\x64;$kit\Lib\$sdkVersion\um\x64;$kit\Lib\$sdkVersion\ucrt\x64;$oneCore"
Push-Location (Split-Path $Destination)
try {
    & $compiler /nologo /std:c++17 /utf-8 /O2 /MT /EHsc /LD /DUNICODE /D_UNICODE "$PSScriptRoot\Command.cpp" /link /OUT:"$Destination\DCopy.Shell.dll" /IMPLIB:Command.lib ole32.lib shlwapi.lib runtimeobject.lib
    if ($LASTEXITCODE) { throw 'Shell extension compilation failed.' }
    & $compiler /nologo /std:c++17 /utf-8 /MT /EHsc "$PSScriptRoot\Test.cpp" ole32.lib
    if ($LASTEXITCODE) { throw 'Shell test compilation failed.' }
    & ".\Test.exe" "$Destination\DCopy.Shell.dll"
    if ($LASTEXITCODE) { throw "Shell test failed at line $LASTEXITCODE." }
} finally { Pop-Location }
Copy-Item "$PSScriptRoot\..\..\Assets\*.png" "$stage\Assets"
[xml]$manifest = Get-Content "$PSScriptRoot\AppxManifest.xml" -Raw
$manifest.Package.Identity.Version = "$Version.0"
$manifest.Package.Identity.Publisher = $Certificate.Subject
$manifest.Save("$stage\AppxManifest.xml")
& "$Sdk\makeappx.exe" pack /o /nv /d $stage /p "$Destination\DCopy.msix"
if ($LASTEXITCODE) { throw 'Identity package creation failed.' }
