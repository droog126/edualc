[CmdletBinding()]
param([ValidateSet('start','stop','status','tunnel')][string]$Action='start')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$cfg = Join-Path $PSScriptRoot 'ssh_config'
$ssh = (Get-Command ssh.exe -CommandType Application | Select-Object -First 1).Source
function Test-EdualcPort([int]$Number) {
    $tcp = [System.Net.Sockets.TcpClient]::new()
    try { return $tcp.ConnectAsync('127.0.0.1',$Number).Wait(800) -and $tcp.Connected }
    catch { return $false }
    finally { $tcp.Dispose() }
}
function Start-EdualcTunnel {
    $ports = 8317,8318,8319,8320
    $busy = @(Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalPort -in $ports -and $_.LocalAddress -in '127.0.0.1','0.0.0.0' })
    if ($busy.Count -gt 0) {
        $saved = if (Test-Path 'tunnel.pid') { [int](Get-Content 'tunnel.pid') } else { -1 }
        $owner = Get-CimInstance Win32_Process -Filter "ProcessId=$saved" -ErrorAction SilentlyContinue
        if ($busy.Count -eq 4 -and @($busy | Where-Object OwningProcess -ne $saved).Count -eq 0 -and $owner.Name -eq 'ssh.exe' -and $owner.CommandLine -match 'edualc-local') { return }
        throw 'Some ports in 8317-8320 are in use. No process was stopped.'
    }
    $arg = @('-N','-T','-F',('"' + $cfg + '"'),'-o','ExitOnForwardFailure=yes','-o','StrictHostKeyChecking=yes')
    foreach ($port in $ports) { $arg += @('-L',('127.0.0.1:{0}:127.0.0.1:{0}' -f $port)) }
    $arg += 'edualc-local'
    $proc = Start-Process -FilePath $ssh -ArgumentList $arg -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru -RedirectStandardError "$PSScriptRoot\tunnel.err"
    $proc.Id | Set-Content -Encoding ascii 'tunnel.pid'
    Start-Sleep -Seconds 2
    if ($proc.HasExited -or !(Test-EdualcPort 8317)) { throw "SSH tunnel not ready. Check $PSScriptRoot\tunnel.err" }
}
if ($Action -eq 'stop') {
    if (Test-EdualcPort 22837) {
        & $ssh -F $cfg edualc-local 'cd ~/edualc && docker compose stop && sudo systemctl poweroff --no-block'
        if ($LASTEXITCODE -ne 0 -and (Test-EdualcPort 22837)) { throw 'The guest did not confirm shutdown.' }
        for($i=0; $i -lt 35 -and (Test-EdualcPort 22837); $i++) { Start-Sleep -Seconds 1 }
        if (Test-EdualcPort 22837) { throw 'The guest is still running. Check status.' }
    }
    Write-Host 'edualc is stopped.'
    exit 0
}
if ($Action -eq 'status') {
    if (!(Test-EdualcPort 22837)) { Write-Host 'VM is stopped.'; exit 0 }
    & $ssh -F $cfg edualc-local 'cd ~/edualc && docker compose ps && df -h /'
    if ($LASTEXITCODE) { throw 'Cannot check services in guest.' }
    Write-Host "Local tunnel: $(Test-EdualcPort 8317)"
    exit 0
}
if ($Action -eq 'tunnel') { Start-EdualcTunnel; exit 0 }
if (!(Test-EdualcPort 22837)) { & "$PSScriptRoot\boot.ps1" }
for ($i=0;$i -lt 30;$i++) {
    & $ssh -F $cfg -o ConnectTimeout=3 edualc-local 'docker info >/dev/null 2>&1' 2>$null
    if ($LASTEXITCODE -eq 0) { break }
    Start-Sleep -Seconds 2
}
if ($i -eq 30) { throw 'Docker did not start. Check boot.log and qemu.err.' }
# Preserve an active desktop and terminal when the user opens Start or Recover again.
& $ssh -F $cfg edualc-local 'cd ~/edualc && sudo systemctl start edualc-hostexec && { if [ "$(docker compose ps --services --filter status=running | sort | xargs)" != "desktop gateway relay" ]; then docker compose up -d --no-build; fi; }'
if ($LASTEXITCODE) { throw 'Compose could not start all services.' }
Start-EdualcTunnel
for ($i=0;$i -lt 40;$i++) {
    $code = & curl.exe -s --noproxy '*' --max-time 3 -o NUL -w '%{http_code}' 'http://127.0.0.1:8317/ui'
    if ($code -eq '200') { break }
    Start-Sleep -Seconds 2
}
if ($code -ne '200') { throw 'The UI is not ready. Run the status shortcut.' }
$control = Join-Path (Split-Path -Parent $PSScriptRoot) 'control\Edualc.exe'
if (Test-Path -LiteralPath $control -PathType Leaf) {
    # A missing external disk must not block the desktop or other healthy shares.
    # Wait for the controller only. The file servers intentionally outlive it;
    # redirecting the entire process tree to a pipeline would keep startup open.
    $restore = Start-Process -FilePath $control -ArgumentList '--restore-shares' -WindowStyle Hidden -PassThru
    try {
        if (-not $restore.WaitForExit(90000)) { Write-Warning 'Shared folders are still connecting. Check the control center.' }
        elseif ($restore.ExitCode -ne 0) { Write-Warning 'Some shared folders need attention. Check the control center.' }
    } finally {
        $restore.Dispose()
    }
}
Write-Host 'edualc ready at http://127.0.0.1:8317/ui'
