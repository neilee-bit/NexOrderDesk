<# Removes the PromoSys Server program, its tasks and firewall rule, and puts the Windows power / shut down settings back.
   The data folder (D:\PromoSysData), the backups and %ProgramData%\PromoSysServer\server.json (with the key) are NOT deleted.
   Run as Administrator. Add -KeepAlwaysOn to leave the "always on" power settings as they are. #>
param([switch]$KeepAlwaysOn)
$ErrorActionPreference = 'Continue'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
foreach ($t in 'PromoSys Server watchdog', 'PromoSys Server') {
  Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction SilentlyContinue
}
Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force
Get-NetFirewallRule -DisplayName 'PromoSys Server' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Remove-Item (Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'PromoSys Orders.lnk') -ErrorAction SilentlyContinue
if (-not $KeepAlwaysOn -and (Test-Path (Join-Path $here 'always-on.ps1'))) { & (Join-Path $here 'always-on.ps1') -Undo }
if ($here -ne (Join-Path $env:ProgramFiles 'PromoSys Server')) { Remove-Item (Join-Path $env:ProgramFiles 'PromoSys Server') -Recurse -Force -ErrorAction SilentlyContinue }
else { Get-ChildItem $here -Exclude 'uninstall-server.ps1' | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host 'PromoSys Server removed. Your data folder, backups and %ProgramData%\PromoSysServer\server.json (with the key) were kept.'
