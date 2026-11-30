<#
  PromoSys Server - install or update on the storage PC (Windows 10 / 11, run as Administrator). Double-click Install.cmd,
  or:  powershell -ExecutionPolicy Bypass -File install-server.ps1 [-DataPath D:\PromoSysData] [-BackupPath E:\PromoSysBackup]

  What it does:
    1. copies PromoSysServer.exe to C:\Program Files\PromoSys Server (an update keeps the key, settings and all data)
    2. data folder D:\PromoSysData (C:\PromoSysData only on a PC without a D: drive); data of an older install in another
       folder is copied there first. Everything is kept in it: Orders\ (one folder per order), archive, backups, logs
    3. writes %ProgramData%\PromoSysServer\server.json, opens the port in Windows Firewall for the office network
    4. task "PromoSys Server": starts with Windows before anyone signs in and restarts itself if it stops;
       task "PromoSys Server watchdog": every 5 minutes checks the server answers, restarts it when not
    5. always-on.ps1: power plan "PromoSys Server (always on)", no sleep, no Shut down in the Start menu, Wake-on-LAN,
       restarts after crashes / power cuts, Windows Update restarts only at night  (skip with -SkipAlwaysOn)
    6. shortcut "PromoSys Orders" on the desktop of this PC, then shows the address + key for PromoSys (Admin -> Company server)
#>
param(
  [string]$DataPath = '',
  [string]$BackupPath = '',
  [switch]$SkipAlwaysOn,
  [int]$Port = 8765,
  [int]$BackupHour = 21,
  [string]$Name = $env:COMPUTERNAME
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
  Write-Host 'Asking for Administrator rights...'
  $argList = "-ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -Port $Port -BackupHour $BackupHour -Name `"$Name`""
  if ($DataPath) { $argList += " -DataPath `"$DataPath`"" }
  if ($BackupPath) { $argList += " -BackupPath `"$BackupPath`"" }
  if ($SkipAlwaysOn) { $argList += ' -SkipAlwaysOn' }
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
$oldCfg = if (Test-Path $cfgPath) { Get-Content $cfgPath -Raw | ConvertFrom-Json } else { $null }

# ---- data folder: D:\PromoSysData (or what was asked); backup on another drive
function FixedDrive($letter) { Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='${letter}:' AND DriveType=3" -ErrorAction SilentlyContinue }
if (-not $DataPath) { $DataPath = if (FixedDrive 'D') { 'D:\PromoSysData' } else { 'C:\PromoSysData' } }
$DataPath = $DataPath.TrimEnd('\')
if (-not $BackupPath -and $oldCfg -and $oldCfg.BackupPath) { $BackupPath = $oldCfg.BackupPath }
if (-not $BackupPath) {
  # another fixed drive than the data drive (not C: when there is a choice) with 20 GB free
  $dataDrive = $DataPath.Substring(0, 1).ToUpper()
  $other = Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Where-Object { $_.DeviceID[0] -ne $dataDrive -and $_.FreeSpace -gt 20GB } |
           Sort-Object @{ Expression = { $_.DeviceID -eq 'C:' } }, @{ Expression = { -$_.FreeSpace } } | Select-Object -First 1
  if ($other) { $BackupPath = "$($other.DeviceID)\PromoSysBackup" }
}

Step 'Stopping the running server (update)'
if (Get-ScheduledTask -TaskName "$taskName watchdog" -ErrorAction SilentlyContinue) { Disable-ScheduledTask -TaskName "$taskName watchdog" -ErrorAction SilentlyContinue | Out-Null }
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) { Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue }
Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

if ($oldCfg -and $oldCfg.DataPath -and ($oldCfg.DataPath.TrimEnd('\') -ne $DataPath) -and (Test-Path $oldCfg.DataPath)) {
  Step "Moving the data from $($oldCfg.DataPath) to $DataPath"
  robocopy $oldCfg.DataPath $DataPath /E /XO /R:2 /W:2 /NP /NFL /NDL | Out-Host
  if ($LASTEXITCODE -ge 8) { throw "Copying the data to $DataPath failed (robocopy $LASTEXITCODE). Nothing was changed - the old folder is still used." }
  $moved = "$($oldCfg.DataPath)-moved-$(Get-Date -Format yyyyMMdd)"
  Rename-Item $oldCfg.DataPath (Split-Path $moved -Leaf) -ErrorAction SilentlyContinue
  Write-Host "  Copied. The old folder is kept as $moved - delete it when PromoSys works from $DataPath."
}

Step "Copying the program to $installDir"
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item $exeSrc (Join-Path $installDir 'PromoSysServer.exe') -Force
foreach ($s in 'restore-server.ps1', 'uninstall-server.ps1', 'always-on.ps1', 'restart-server-pc.cmd', 'SERVER_SETUP.md') { if (Test-Path (Join-Path $here $s)) { Copy-Item (Join-Path $here $s) $installDir -Force } }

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
New-Item -ItemType Directory -Force -Path (Join-Path $DataPath 'Orders') | Out-Null
if ($BackupPath) { New-Item -ItemType Directory -Force -Path $BackupPath | Out-Null }
# people on this PC can open and search the order folders; only the server (SYSTEM) and Administrators change them
icacls $DataPath /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null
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

Step 'Watchdog (task "PromoSys Server watchdog", every 5 minutes)'
$check = "try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 20 -Uri 'http://127.0.0.1:$Port/' | Out-Null } catch { Stop-ScheduledTask -TaskName '$taskName'; Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Seconds 3; Start-ScheduledTask -TaskName '$taskName' }"
$wAction = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -Command `"$check`""
$wTrigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(5) -RepetitionInterval (New-TimeSpan -Minutes 5)
$wSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 2) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName "$taskName watchdog" -Action $wAction -Trigger $wTrigger -Settings $wSettings -Principal $principal -Force | Out-Null

if (-not $SkipAlwaysOn) { & (Join-Path $here 'always-on.ps1') }
else {
  Step 'Keep the server PC awake'
  powercfg /change standby-timeout-ac 0 | Out-Null
  powercfg /change hibernate-timeout-ac 0 | Out-Null
}

Step 'Desktop shortcut "PromoSys Orders"'
try {
  $ws = New-Object -ComObject WScript.Shell
  $lnk = $ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'PromoSys Orders.lnk'))
  $lnk.TargetPath = Join-Path $DataPath 'Orders'
  $lnk.Description = 'One folder per order: number - customer - order name - coordinator'
  $lnk.Save()
} catch { Write-Host "  (shortcut not made: $_)" }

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
Write-Host "  Status page: http://localhost:$Port      Order folders: $DataPath\Orders  (shortcut 'PromoSys Orders' on the desktop)"
if ($BackupPath) { Write-Host "  Nightly backup copy: $BackupPath (at ${BackupHour}:00)" }
if (-not $BackupPath) { Write-Host '  No backup disk found: run again with -BackupPath E:\PromoSysBackup (a second disk or USB drive).' -ForegroundColor Yellow }
Write-Host ''
Read-Host 'Press Enter to close'
