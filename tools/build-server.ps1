<#
  Builds the PromoSys Server package for the storage PC:  <Out>\PromoSys_Server_<Version>.zip
    PromoSysServer.exe (self-contained, no .NET needed on the server PC), Install.cmd, install-server.ps1,
    uninstall-server.ps1, restore-server.ps1, SERVER_SETUP.md
#>
param([Parameter(Mandatory)][string]$Version, [string]$Out = 'release')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
  $stage = Join-Path $env:TEMP "promosys-server-$Version"
  if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
  & dotnet publish 'src\PromoSys.Server\PromoSys.Server.csproj' -c Release -r win-x64 --self-contained true -nologo `
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
      -p:DebugType=none "-p:Version=$Version" -o $stage
  if ($LASTEXITCODE -ne 0) { throw 'dotnet publish (server) failed.' }
  if (-not (Test-Path (Join-Path $stage 'PromoSysServer.exe'))) { throw 'PromoSysServer.exe was not produced.' }
  Get-ChildItem $stage -Exclude 'PromoSysServer.exe' | Remove-Item -Recurse -Force
  Copy-Item 'server\*' $stage
  New-Item -ItemType Directory -Force -Path $Out | Out-Null
  $zip = Join-Path $Out "PromoSys_Server_$Version.zip"
  if (Test-Path $zip) { Remove-Item $zip -Force }
  Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
  # quick self-check: start it on a free port with a temporary config and ask it for its status
  $cfg = Join-Path $env:TEMP 'promosys-server-test.json'
  $data = Join-Path $env:TEMP 'promosys-server-testdata'
  @{ Port = 18765; DataPath = $data; ApiKey = 'PSK-TEST-TEST-TEST-TEST'; Name = 'CI' } | ConvertTo-Json | Set-Content $cfg
  $p = Start-Process (Join-Path $stage 'PromoSysServer.exe') -ArgumentList "--config `"$cfg`"" -PassThru -WindowStyle Hidden
  try {
    $ok = $false
    for ($i = 0; $i -lt 30 -and -not $ok; $i++) {
      Start-Sleep 1
      try { $r = Invoke-RestMethod 'http://localhost:18765/api/ping' -Headers @{ 'X-PromoSys-Key' = 'PSK-TEST-TEST-TEST-TEST' } -TimeoutSec 3; $ok = $r.ok } catch { }
    }
    if (-not $ok) { throw 'PromoSysServer.exe did not answer its status check.' }
    Invoke-RestMethod -Method Put 'http://localhost:18765/api/files/documents/test/a.txt' -Headers @{ 'X-PromoSys-Key' = 'PSK-TEST-TEST-TEST-TEST' } -Body 'hello' | Out-Null
    $back = Invoke-RestMethod 'http://localhost:18765/api/files/documents/test/a.txt' -Headers @{ 'X-PromoSys-Key' = 'PSK-TEST-TEST-TEST-TEST' }
    if ($back -ne 'hello') { throw "File round trip failed ($back)." }
    Write-Host "PromoSys Server $Version checked: status + file round trip OK"
  } finally { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue }
  Write-Host "Built $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
} finally { Pop-Location }
