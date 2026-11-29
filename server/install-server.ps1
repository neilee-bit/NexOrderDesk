<#
  PromoSys Server - install / update on the storage PC (Windows 10 / 11, run as Administrator).

    powershell -ExecutionPolicy Bypass -File install-server.ps1 -DataPath D:\PromoSysData -BackupPath E:\PromoSysBackup

  What it does:
    1. copies PromoSysServer.exe to C:\Program Files\PromoSys Server
    2. writes %ProgramData%\PromoSysServer\server.json (keeps the existing key and settings when updating)
    3. opens the port in Windows Firewall for the office network (Private / Domain networks only)
    4. registers the task "PromoSys Server": starts with Windows (before anyone signs in), restarts itself if it stops
    5. keeps the PC from going to sleep, starts the server and shows the address + key for PromoSys (Admin → Company server)
#>
param(
  [string]$DataPath = 'C:\PromoSysData',
  [string]$BackupPath = '',
  [int]$Port = 8765,
  [int]$BackupHour = 21,
  [string]$Name = $env:COMPUTERNAME
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
  Write-Host 'Asking for Administrator rights...'
  $argList = "-ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -DataPath `"$DataPath`" -Port $Port -BackupHour $BackupHour -Name `"$Name`""
  if ($BackupPath) { $argList += " -BackupPath `"$BackupPath`"" }
  Start-Process powershell -Verb RunAs -ArgumentList $argList
  exit
}

function Step($t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Green }
$exeSrc = Join-Path $here 'PromoSysServer.exe'
if (-not (Test-Path $exeSrc)) { throw "PromoSysServer.exe was not found next to this script ($here)." }
$installDir = Join-Path $env:ProgramFiles 'PromoSys Server'
$cfgDir = Join-Path $env:ProgramData 'PromoSysServer'
$cfgPath = Join-Path $cfgDir 'server.json'
$taskName = 'PromoSys Server'

Step 'Stopping the running server (update)'
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue }
Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

Step "Copying the program to $installDir"
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item $exeSrc (Join-Path $installDir 'PromoSysServer.exe') -Force
foreach ($s in 'restore-server.ps1', 'uninstall-server.ps1', 'SERVER_SETUP.md') { if (Test-Path (Join-Path $here $s)) { Copy-Item (Join-Path $here $s) $installDir -Force } }

Step 'Settings (server.json)'
New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
$cfg = if (Test-Path $cfgPath) { Get-Content $cfgPath -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
function SetProp($o, $n, $v) { if ($o.PSObject.Properties[$n]) { $o.$n = $v } else { $o | Add-Member -NotePropertyName $n -NotePropertyValue $v } }
SetProp $cfg 'Port' $Port
SetProp $cfg 'DataPath' $DataPath
SetProp $cfg 'BackupPath' $BackupPath
SetProp $cfg 'BackupHour' $BackupHour
SetProp $cfg 'Name' $Name
if (-not $cfg.PSObject.Properties['KeepSnapshots']) { SetProp $cfg 'KeepSnapshots' 30 }
if (-not $cfg.PSObject.Properties['MaxFileMb']) { SetProp $cfg 'MaxFileMb' 200 }
if (-not $cfg.PSObject.Properties['ApiKey'] -or -not $cfg.ApiKey) { SetProp $cfg 'ApiKey' (& (Join-Path $installDir 'PromoSysServer.exe') --config "$env:TEMP\promosys-key.json" --show-key) }
Remove-Item "$env:TEMP\promosys-key.json" -ErrorAction SilentlyContinue
$cfg | ConvertTo-Json | Set-Content -Path $cfgPath -Encoding UTF8
New-Item -ItemType Directory -Force -Path $DataPath | Out-Null
if ($BackupPath) { New-Item -ItemType Directory -Force -Path $BackupPath | Out-Null }
# only Administrators and SYSTEM can read the key file
icacls $cfgDir /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' | Out-Null

Step "Windows Firewall: port $Port for the office network"
Get-NetFirewallRule -DisplayName 'PromoSys Server' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
New-NetFirewallRule -DisplayName 'PromoSys Server' -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow -Profile Private, Domain | Out-Null
$public = Get-NetConnectionProfile | Where-Object NetworkCategory -eq 'Public'
if ($public) {
  Write-Host "  The network '$($public[0].Name)' is set to Public - other PCs cannot connect. Setting it to Private (office network)." -ForegroundColor Yellow
  $public | Set-NetConnectionProfile -NetworkCategory Private
}

Step 'Start with Windows (task "PromoSys Server")'
$action = New-ScheduledTaskAction -Execute (Join-Path $installDir 'PromoSysServer.exe') -WorkingDirectory $installDir
$trigger = New-ScheduledTaskTrigger -AtStartup
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable `
  -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
$principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null

Step 'Keep the server PC awake'
powercfg /change standby-timeout-ac 0 | Out-Null
powercfg /change hibernate-timeout-ac 0 | Out-Null

Step 'Starting'
Start-ScheduledTask -TaskName $taskName
$ok = $false
for ($i = 0; $i -lt 30; $i++) {
  Start-Sleep -Seconds 1
  try { Invoke-RestMethod -Uri "http://localhost:$Port/api/ping" -Headers @{ 'X-PromoSys-Key' = $cfg.ApiKey } -TimeoutSec 3 | Out-Null; $ok = $true; break } catch { }
}
if (-not $ok) { throw "The server did not start. See $DataPath\logs for details." }

$ips = Get-NetIPAddress -AddressFamily IPv4 | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } | Select-Object -ExpandProperty IPAddress
Write-Host ''
Write-Host '  PromoSys Server is running.' -ForegroundColor Green
Write-Host ''
Write-Host '  In PromoSys: Admin -> Company server & backups -> "PromoSys Server":'
foreach ($ip in $ips) { Write-Host "     Address:  http://${ip}:$Port" -ForegroundColor Cyan }
Write-Host "     Key:      $($cfg.ApiKey)" -ForegroundColor Cyan
Write-Host ''
Write-Host '  Give this PC a fixed IP address in your router (DHCP reservation), so the address never changes.'
Write-Host "  Status page: http://localhost:$Port"
if (-not $BackupPath) { Write-Host '  No backup disk set: run again with -BackupPath E:\PromoSysBackup (a second disk or USB drive).' -ForegroundColor Yellow }
Write-Host ''
Read-Host 'Press Enter to close'
