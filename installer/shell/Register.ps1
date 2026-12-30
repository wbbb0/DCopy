param([ValidateSet('Install','Remove')]$Action)
$ErrorActionPreference = 'Stop'
try {
    $old = Get-AppxPackage -Name DCopy.Explorer | Where-Object Publisher -eq 'CN=DCopy Local Test'
    foreach ($package in $old) {
        Remove-AppxPackage -Package $package.PackageFullName
    }
    if ($Action -eq 'Install') {
        Add-AppxPackage -Path "$PSScriptRoot\DCopy.msix" -ExternalLocation $PSScriptRoot
        if (!(Get-AppxPackage -Name DCopy.Explorer)) { throw 'Package registration not found.' }
    }
} catch {
    $_.Exception.Message | Set-Content "$env:LOCALAPPDATA\DCopy-shell-error.log" -Encoding UTF8
    exit 1
}
