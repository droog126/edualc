param([switch]$Live,[switch]$Screenshots)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$fw=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath '.\edualc.ico')) { & .\src\Icon.ps1 }
$files = @(Get-ChildItem -LiteralPath '.\src' -File -Filter '*.cs' | ForEach-Object { $_.FullName })
if (Test-Path -LiteralPath '.\EdualcControlTests.exe') { throw '上次的测试文件仍然存在。' }
& "$fw\csc.exe" /nologo /target:exe /platform:x64 /codepage:65001 /optimize+ /main:EdualcControl.ControlTests /reference:System.Core.dll /reference:System.Xaml.dll /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll "/reference:$fw\WPF\PresentationCore.dll" "/reference:$fw\WPF\PresentationFramework.dll" "/reference:$fw\WPF\WindowsBase.dll" /resource:src\Main.xaml,Main.xaml /resource:edualc.ico,edualc.ico /out:EdualcControlTests.exe $files .\tests\ControlTests.cs .\tests\Live.cs .\tests\Screenshots.cs
if ($LASTEXITCODE -ne 0) { throw '测试未能编译。' }
try {
    $options = @()
    if($Live){$options += 'live'}
    if($Screenshots){$options += 'docs'}
    & .\EdualcControlTests.exe @options
    if ($LASTEXITCODE -ne 0) { throw '测试未通过。' }
} finally {
    Remove-Item -LiteralPath '.\EdualcControlTests.exe' -Force
}
