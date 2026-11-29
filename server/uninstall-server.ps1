<# Removes the PromoSys Server program, task and firewall rule. The data folder and backups are NOT deleted. (Run as Administrator.) #>
$ErrorActionPreference = 'Continue'
Stop-ScheduledTask -TaskName 'PromoSys Server' -ErrorAction SilentlyContinue
Unregister-ScheduledTask -TaskName 'PromoSys Server' -Confirm:$false -ErrorAction SilentlyContinue
Get-Process PromoSysServer -ErrorAction SilentlyContinue | Stop-Process -Force
Get-NetFirewallRule -DisplayName 'PromoSys Server' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Remove-Item (Join-Path $env:ProgramFiles 'PromoSys Server') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'PromoSys Server removed. Your data folder, backups and %ProgramData%\PromoSysServer\server.json (with the key) were kept.'
