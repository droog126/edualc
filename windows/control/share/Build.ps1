[CmdletBinding()]
param([string]$Compiler = 'go.exe', [string]$Output = 'ProjectShare.exe')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler=(Get-Command $Compiler -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
& $compiler mod verify
if($LASTEXITCODE){throw '依赖校验未通过。'}
& $compiler test -p 2 .
if($LASTEXITCODE){throw '目录访问测试未通过。'}
$artifact=Join-Path (Split-Path -Parent $PSScriptRoot) $Output
& $compiler build -p 2 -trimpath -o $artifact .
if($LASTEXITCODE){throw '共享组件编译失败。'}
Get-Item -LiteralPath $artifact | Select-Object FullName,Length,LastWriteTime
