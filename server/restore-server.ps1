<#
  Restores the PromoSys Server data from the backup disk (run as Administrator on the server PC).
    powershell -ExecutionPolicy Bypass -File restore-server.ps1               (uses BackupPath and DataPath from server.json)
    powershell -ExecutionPolicy Bypass -File restore-server.ps1 -From E:\PromoSysBackup -To D:\PromoSysData
  Files that exist in the backup are copied back; newer files already in the data folder are kept.
  To go back to the order archive of an earlier day: unzip BackupPath\snapshots\archive-yyyy-MM-dd.zip into DataPath\archive.
#>
param([string]$From = '', [string]$To = '')
$ErrorActionPreference = 'Stop'
$cfgPath = Join-Path $env:ProgramData 'PromoSysServer\server.json'
$cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
if (-not $From) { $From = $cfg.BackupPath }
if (-not $To) { $To = $cfg.DataPath }
$src = Join-Path $From 'current'
if (-not (Test-Path $src)) { throw "No backup found in $src." }
Write-Host "Restoring $src  ->  $To"
Stop-ScheduledTask -TaskName 'PromoSys Server' -ErrorAction SilentlyContinue
Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force
robocopy $src $To /E /XO /R:2 /W:2 /NP /NFL /NDL | Out-Host
Start-ScheduledTask -TaskName 'PromoSys Server'
Write-Host 'Done. The server has been started again.'
