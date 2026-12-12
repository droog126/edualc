[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot 'Edualc.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw '请先运行 Build.ps1。' }
$shell = New-Object -ComObject WScript.Shell
$locations = @([Environment]::GetFolderPath('DesktopDirectory'),[Environment]::GetFolderPath('Programs'))
foreach ($folder in $locations){
    $path = Join-Path $folder 'edualc 控制中心.lnk'
    $link = $shell.CreateShortcut($path)
    if ((Test-Path -LiteralPath $path) -and ($link.TargetPath -ine $exe -or $link.Arguments)) {
        throw "有同名快捷方式，未替换 $path"
    }
    $link.TargetPath = $exe
    $link.WorkingDirectory = $PSScriptRoot
    $link.Description = '启动或关闭 edualc，打开桌面、终端和控制台，管理共享文件夹。'
    $link.IconLocation = "$exe,0"
    $link.WindowStyle = 1
    $link.Save()
    $verified = $shell.CreateShortcut($path)
    if ($verified.TargetPath -ine $exe -or $verified.Arguments -or -not (Test-Path -LiteralPath $verified.TargetPath)) {
        throw "快捷方式校验失败 $path"
    }
    [pscustomobject]@{Shortcut=$path;Target=$verified.TargetPath;Icon=$verified.IconLocation}
}
