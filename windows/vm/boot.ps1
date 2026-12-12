$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$bin=$env:EDUALC_QEMU_EXE
if (!$bin) { $bin=(Get-Command qemu-system-x86_64.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
if (!(Test-Path -LiteralPath 'edualc.qcow2' -PathType Leaf)) { throw 'Place the existing Debian guest disk in windows\vm\edualc.qcow2 first.' }
if(!(Test-Path -LiteralPath $bin)){throw 'The local QEMU runtime is missing.'}
if(Get-NetTCPConnection -LocalPort 22837 -State Listen -ErrorAction SilentlyContinue){throw 'VM SSH port 22837 already in use'}
$vmArgs=@('-name','edualc-local','-accel','whpx,kernel-irqchip=off','-machine','q35','-cpu','qemu64,+ssse3,+sse4.1,+sse4.2,+popcnt,-svm','-smp','2','-m','4096',
  '-display','none','-nodefaults','-monitor','none','-serial','file:boot.log','-no-reboot',
  '-drive','if=virtio,format=qcow2,file=edualc.qcow2',
  '-netdev','user,id=net0,hostfwd=tcp:127.0.0.1:22837-:22','-device','virtio-net-pci,netdev=net0,mac=52:54:00:ED:83:17',
  '-device','virtio-rng-pci','-rtc','base=utc')
if (Test-Path -LiteralPath 'seed.iso' -PathType Leaf) {
  $vmArgs += @('-drive','if=virtio,format=raw,readonly=on,file=seed.iso')
}
$p=Start-Process -FilePath $bin -ArgumentList $vmArgs -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput "$PSScriptRoot\qemu.out" -RedirectStandardError "$PSScriptRoot\qemu.err"
$p.Id | Set-Content -Encoding ascii vm.pid
Start-Sleep -Seconds 2
if($p.HasExited){throw (Get-Content qemu.err -Tail 10 | Out-String)}
"VM PID $($p.Id)"
