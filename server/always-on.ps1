<#
  PromoSys Server PC - always on, best performance (run as Administrator; install-server.ps1 runs it for you).

    powershell -ExecutionPolicy Bypass -File always-on.ps1            set everything up
    powershell -ExecutionPolicy Bypass -File always-on.ps1 -Undo      back to the Windows defaults (Balanced plan, Shut down visible)

  What it does:
    1. power plan "PromoSys Server (always on)" based on Ultimate / High Performance: never sleeps or hibernates, disks never
       stop, processor always at full speed, USB / PCI Express / network power saving off, the screen only turns off
    2. power and sleep buttons (and a laptop lid) do nothing, so the PC is not switched off by accident
    3. Shut down / Restart / Sleep are removed from the Start menu, Ctrl+Alt+Del and the sign-in screen
       (an Administrator can still restart for maintenance: restart-server-pc.cmd, or "shutdown /r /t 0")
    4. hibernation and Fast Startup off (Fast Startup stops Wake-on-LAN and makes Windows "half shut down")
    5. Wake-on-LAN switched on for the network adapters - the PromoSys apps switch this PC on when it does not answer
    6. Windows restarts by itself after a crash and never stops at "Startup Repair" after a power cut
    7. Windows Update keeps updating, but restarts only at night (outside 06:00 - 23:00); the server starts again by itself
  Also set in the BIOS / UEFI (see SERVER_SETUP.md): "Restore on AC power loss = Power On" and "Wake on LAN = Enabled".
#>
param([switch]$Undo, [int]$ActiveStart = 6, [int]$ActiveEnd = 23)
$ErrorActionPreference = 'Continue'
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
  $argList = "-ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -ActiveStart $ActiveStart -ActiveEnd $ActiveEnd"
  if ($Undo) { $argList += ' -Undo' }
  Start-Process powershell -Verb RunAs -ArgumentList $argList
  exit
}

function Step($t) { Write-Host "  - $t" }
function RegSet($path, $name, $value, $type = 'DWord') {
  if (-not (Test-Path $path)) { New-Item -Path $path -Force | Out-Null }
  New-ItemProperty -Path $path -Name $name -Value $value -PropertyType $type -Force | Out-Null
}
function RegDel($path, $name) { Remove-ItemProperty -Path $path -Name $name -ErrorAction SilentlyContinue }

$planGuid = '5f1c3a2e-7b9d-4e61-a8c0-2d4b6e8f9a17'          # "PromoSys Server (always on)" - the same GUID every time
$balanced = '381b4222-f694-41f0-9685-ff5bb260df2e'
$explorerPol = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer'
$systemPol = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
$wuPol = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate'

if ($Undo) {
  Write-Host 'Putting the Windows defaults back...' -ForegroundColor Yellow
  powercfg -setactive $balanced | Out-Null
  powercfg -delete $planGuid 2>$null | Out-Null
  RegDel $explorerPol 'NoClose'
  RegDel $systemPol 'ShutdownWithoutLogon'
  RegDel $wuPol 'SetActiveHours'; RegDel $wuPol 'ActiveHoursStart'; RegDel $wuPol 'ActiveHoursEnd'
  powercfg /hibernate on 2>$null | Out-Null
  Write-Host 'Done. Shut down is available again (sign out and in, or restart, to see it in the Start menu).'
  return
}

Write-Host ''
Write-Host '==> Always on + best performance for the PromoSys Server PC' -ForegroundColor Green

# ---- 1. power plan
$have = (powercfg -list) -match $planGuid
if (-not $have) {
  $made = $false
  foreach ($base in 'e9a42b02-d5df-448d-aa00-03f14749eb61', '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c', $balanced) {   # Ultimate, High performance, Balanced
    powercfg -duplicatescheme $base $planGuid 2>$null | Out-Null
    if ((powercfg -list) -match $planGuid) { $made = $true; break }
  }
  if (-not $made) { Write-Host '  ! The power plan could not be made; the current plan is changed instead.' -ForegroundColor Yellow; $planGuid = (powercfg -getactivescheme) -replace '.*GUID: ([0-9a-f-]+).*', '$1' }
}
powercfg -changename $planGuid 'PromoSys Server (always on)' 'Never sleeps, full performance, no power saving on disks / USB / network.' 2>$null | Out-Null
$settings = @(
  # subgroup, setting, value  (both on mains power and on battery / UPS)
  @('SUB_SLEEP', 'STANDBYIDLE', 0), @('SUB_SLEEP', 'HIBERNATEIDLE', 0), @('SUB_SLEEP', 'HYBRIDSLEEP', 0), @('SUB_SLEEP', 'RTCWAKE', 1),
  @('SUB_SLEEP', '7bc4a2f9-d8fc-4469-b07b-33eb785aaca0', 0),       # unattended sleep timeout
  @('SUB_DISK', 'DISKIDLE', 0),
  @('SUB_BUTTONS', 'PBUTTONACTION', 0), @('SUB_BUTTONS', 'SBUTTONACTION', 0), @('SUB_BUTTONS', 'LIDACTION', 0),
  @('SUB_PROCESSOR', 'PROCTHROTTLEMIN', 100), @('SUB_PROCESSOR', 'PROCTHROTTLEMAX', 100),
  @('SUB_PCIEXPRESS', 'ASPM', 0),
  @('2a737441-1930-4402-8d77-b2bebba308a3', '48e6b7a6-50f5-4782-a5d4-53bb8f07e226', 0),   # USB selective suspend off
  @('19cbb8fa-5279-450e-9fac-8a3d5fedd0c1', '12bbebe6-58d6-4636-95bb-3217ef867c1a', 0),   # wireless adapter: maximum performance
  @('SUB_VIDEO', 'VIDEOIDLE', 600)                                 # only the screen turns off after 10 minutes
)
foreach ($s in $settings) {
  powercfg -setacvalueindex $planGuid $s[0] $s[1] $s[2] 2>$null | Out-Null
  powercfg -setdcvalueindex $planGuid $s[0] $s[1] $s[2] 2>$null | Out-Null
}
powercfg -setactive $planGuid | Out-Null
Step 'Power plan "PromoSys Server (always on)" is active (no sleep, full performance, power button does nothing)'

# ---- 4. hibernation and Fast Startup off
powercfg /hibernate off 2>$null | Out-Null
RegSet 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' 'HiberbootEnabled' 0
Step 'Hibernation and Fast Startup off'

# ---- 3. no Shut down / Restart / Sleep for people using this PC
RegSet $explorerPol 'NoClose' 1
RegSet $systemPol 'ShutdownWithoutLogon' 0
Step 'Shut down / Restart / Sleep removed from Start, Ctrl+Alt+Del and the sign-in screen'

# ---- 5. network adapters: never switched off to save power, Wake-on-LAN on
$nics = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Disabled' })
foreach ($n in $nics) {
  try { Set-NetAdapterPowerManagement -Name $n.Name -AllowComputerToTurnOffDevice Disabled -WakeOnMagicPacket Enabled -ErrorAction Stop -NoRestart } catch { }
  try { Set-NetAdapterPowerManagement -Name $n.Name -SelectiveSuspend Disabled -DeviceSleepOnDisconnect Disabled -ErrorAction SilentlyContinue -NoRestart } catch { }
  # driver options (names differ per make; missing ones are skipped)
  foreach ($kv in @(@('*WakeOnMagicPacket', '1'), @('S5WakeOnLan', '1'), @('*EEE', '0'), @('EEELinkAdvertisement', '0'), @('EnableGreenEthernet', '0'),
                    @('GigaLite', '0'), @('PowerSavingMode', '0'), @('*SelectiveSuspend', '0'), @('ULPMode', '0'), @('AutoPowerSaveModeEnabled', '0'))) {
    try { Set-NetAdapterAdvancedProperty -Name $n.Name -RegistryKeyword $kv[0] -RegistryValue $kv[1] -NoRestart -ErrorAction Stop } catch { }
  }
  try { powercfg /deviceenablewake "$($n.InterfaceDescription)" 2>$null | Out-Null } catch { }
  Write-Host "  - Network adapter '$($n.Name)': always on, Wake-on-LAN on (MAC $($n.MacAddress))"
}

# ---- 6. restart after a crash, no "Startup Repair" stop after a power cut
RegSet 'HKLM:\SYSTEM\CurrentControlSet\Control\CrashControl' 'AutoReboot' 1
bcdedit /set '{current}' bootstatuspolicy ignoreallfailures 2>$null | Out-Null
bcdedit /timeout 5 2>$null | Out-Null
Step 'Restarts by itself after a crash; starts normally after a power cut'

# ---- 7. Windows Update: restarts only at night
RegSet $wuPol 'SetActiveHours' 1
RegSet $wuPol 'ActiveHoursStart' $ActiveStart
RegSet $wuPol 'ActiveHoursEnd' $ActiveEnd
Step ("Windows Update restarts only outside {0:00}:00 - {1:00}:00 (the server starts again by itself)" -f $ActiveStart, $ActiveEnd)

Write-Host ''
Write-Host '  In the BIOS / UEFI of this PC also set (once, see SERVER_SETUP.md):' -ForegroundColor Cyan
Write-Host '    "Restore on AC Power Loss" / "After Power Failure" = Power On'
Write-Host '    "Wake on LAN" / "Power On by PCI-E" = Enabled,  "ErP / EuP Ready" = Disabled'
Write-Host ''
