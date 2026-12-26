# watch.ps1 -Id <process id of the game> -Out <series dir>
# Looks after the PC while run_m3.sh plays (M3_WATCH=1 starts it). It gives the game a low priority, writes the load to <Out>/load.csv every 10 s
# and closes that game when the graphics card gets hot, the processor stays at its limit, memory runs short, or Windows logs a hardware or display
# driver error. Then it leaves the file <Out>/stop with the reason, and run_m3.sh starts nothing more until somebody deletes it.
param([int]$Id, [string]$Out, [int]$MaxGpuTemp = 72, [int]$MinFreeMb = 6000)
$csv = Join-Path $Out 'load.csv'
if (-not (Test-Path $csv)) { 'time,cpu,gpu_temp,gpu_use,gpu_watt,gpu_mb,game_mb,free_mb' | Out-File $csv -Encoding ascii }
$start = Get-Date; $busy = 0
$silent = @{ any = 0 }   # looks in a row without a temperature: of all cards, and of each card that has given one before
$smi = [bool](Get-Command nvidia-smi -ErrorAction SilentlyContinue)   # without it (another make of card) everything but the card is watched
$game = Get-Process -Id $Id -ErrorAction SilentlyContinue
if (-not $game -or $game.ProcessName -ne 'DawnOfWar4') { exit }   # never another program
try { $game.PriorityClass = 'BelowNormal' } catch { }
while ($true) {
  $game = Get-Process -Id $Id -ErrorAction SilentlyContinue
  if (-not $game -or $game.ProcessName -ne 'DawnOfWar4') { break }
  $gpu = $null; $temp = 0; $mute = 0
  if ($smi) {
    # one line per card, the hottest counts. A card that has dropped out answers with a text instead of a number: that is trouble, too, even while
    # another card goes on, but one odd answer may be chance
    $cards = @()
    try {
      $cards = @(nvidia-smi --query-gpu=temperature.gpu,utilization.gpu,power.draw,memory.used,uuid --format=csv,noheader,nounits |
        ForEach-Object { , @(($_ -split ',').Trim()) } | Where-Object { $_.Count -ge 5 -and $_[0] -match '^\d+(\.\d+)?$' })
    } catch { }
    foreach ($k in @($silent.Keys)) { $silent[$k]++ }
    foreach ($c in $cards) { $silent.any = 0; $silent[$c[4]] = 0; if (-not $gpu -or [double]$c[0] -gt $temp) { $gpu = $c; $temp = [double]$c[0] } }
    $mute = ($silent.Values | Measure-Object -Maximum).Maximum
  }
  if (-not $gpu) { $gpu = @('', '', '', '') }
  $free = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1KB)
  $cpu = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
  ('{0:HH:mm:ss},{1},{2},{3},{4},{5},{6},{7}' -f (Get-Date), $cpu, $gpu[0], $gpu[1], $gpu[2], $gpu[3], [int]($game.WorkingSet64 / 1MB), $free) | Out-File $csv -Append -Encoding ascii
  if ($cpu -ge 90) { $busy++ } else { $busy = 0 }
  $why = ''
  if ($temp -ge $MaxGpuTemp) { $why = "the graphics card has $temp degrees" }
  elseif ($mute -ge 3) { $why = 'a graphics card does not answer' }
  elseif ($busy -ge 6) { $why = 'the processor has been at 90 % for a minute' }
  elseif ($free -lt $MinFreeMb) { $why = "only $free MB of memory are free" }
  else {
    $bad = Get-WinEvent -FilterHashtable @{ LogName = 'System'; StartTime = $start; ProviderName = 'Microsoft-Windows-WHEA-Logger', 'nvlddmkm', 'Display' } -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($bad) { $why = "Windows logged $($bad.ProviderName) $($bad.Id) at $($bad.TimeCreated)" }
  }
  if ($why) {
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $why" | Out-File (Join-Path $Out 'stop') -Encoding ascii
    Stop-Process -Id $Id -Force
    break
  }
  Start-Sleep -Seconds 10
}
