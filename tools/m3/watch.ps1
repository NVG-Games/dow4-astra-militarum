# watch.ps1 -Id <process id of the game> -Out <series dir>
# Looks after the PC while run_m3.sh plays (M3_WATCH=1 starts it). It gives the game a low priority, writes the load to <Out>/load.csv every 10 s
# and closes that game when the graphics card gets hot, memory runs short, or Windows logs a hardware or display driver error. Then it leaves
# the file <Out>/stop with the reason, and run_m3.sh starts nothing more until somebody deletes it.
param([int]$Id, [string]$Out, [int]$MaxGpuTemp = 75, [int]$MinFreeMb = 6000)
$csv = Join-Path $Out 'load.csv'
if (-not (Test-Path $csv)) { 'time,cpu,gpu_temp,gpu_use,gpu_watt,gpu_mb,game_mb,free_mb' | Out-File $csv -Encoding ascii }
$start = Get-Date; $silent = 0
$game = Get-Process -Id $Id -ErrorAction SilentlyContinue
if (-not $game -or $game.ProcessName -ne 'DawnOfWar4') { exit }   # never another program
try { $game.PriorityClass = 'BelowNormal' } catch { }
while ($true) {
  $game = Get-Process -Id $Id -ErrorAction SilentlyContinue
  if (-not $game -or $game.ProcessName -ne 'DawnOfWar4') { break }
  $gpu = @(); $temp = 0.0
  try { $gpu = ((nvidia-smi --query-gpu=temperature.gpu,utilization.gpu,power.draw,memory.used --format=csv,noheader,nounits) -split ',').Trim() } catch { }
  # a card that has dropped out answers with a text instead of a number: that is trouble, too, but one odd answer may be chance
  if ($gpu.Count -ge 4 -and [double]::TryParse($gpu[0], [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$temp)) { $silent = 0 }
  else { $silent++; $gpu = @('', '', '', '') }
  $free = [int]((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1KB)
  $cpu = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
  ('{0:HH:mm:ss},{1},{2},{3},{4},{5},{6},{7}' -f (Get-Date), $cpu, $gpu[0], $gpu[1], $gpu[2], $gpu[3], [int]($game.WorkingSet64 / 1MB), $free) | Out-File $csv -Append -Encoding ascii
  $why = ''
  if ($temp -ge $MaxGpuTemp) { $why = "the graphics card has $temp degrees" }
  elseif ($silent -ge 3) { $why = 'the graphics card does not answer' }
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
