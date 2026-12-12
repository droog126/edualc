[CmdletBinding()]
param([string]$Output='Edualc.exe')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fw=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath '.\edualc.ico')) { & .\src\Icon.ps1 }
$files = @(Get-ChildItem -LiteralPath '.\src' -File -Filter '*.cs' | ForEach-Object { $_.FullName })
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /win32icon:edualc.ico /win32manifest:src\app.manifest /reference:System.Core.dll /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll "/reference:$fw\WPF\PresentationCore.dll" "/reference:$fw\WPF\PresentationFramework.dll" "/reference:$fw\WPF\WindowsBase.dll" /resource:src\Main.xaml,Main.xaml /resource:edualc.ico,edualc.ico "/out:$Output" $files
if ($LASTEXITCODE -ne 0) { throw 'edualc 编译未通过。' }
Get-Item -LiteralPath $Output | Select-Object FullName,Length,LastWriteTime
