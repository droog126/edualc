#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$InstallShortcuts,
    [switch]$Screenshots,
    [string]$Go = 'go.exe'
)
$ErrorActionPreference='Stop'
$control=Join-Path $PSScriptRoot 'control'
Push-Location -LiteralPath $PSScriptRoot
try {
    & (Join-Path $control 'share\Build.ps1') -Compiler $Go
    & (Join-Path $control 'Build.ps1')
    & (Join-Path $control 'tests\Run.ps1') -Screenshots:$Screenshots
    if ($InstallShortcuts) {
        & (Join-Path $control 'Install-Shortcuts.ps1')
    }
} finally {
    Pop-Location
}
