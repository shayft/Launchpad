param(
  # A test copy built with `dotnet publish -o <folder>`; it runs with its own data folder, never the daily one.
  [Parameter(Mandatory)][string]$Published,
  # As Launchpad.exe --soak takes it: opens, or opens x searches ("1000x300").
  [string]$Rounds = '1000x300',
  [string]$Out = 'D:\temp\lp-soak'
)
# Memory over many opens and searches (7 Dec 2026): runs Launchpad.exe --soak in a test copy with copies of the daily
# layout, settings, apps and icons, and samples from outside every 10 s what the app's soak.csv can't hold: graphics
# memory (Windows' GPU Process Memory counters: committed, and in use from the shared memory an integrated graphics
# chip has) beside private memory. The soak runs cloaked and never takes the keyboard. Prints soak.csv and a summary,
# and deletes its data folder.
$ErrorActionPreference = 'Stop'
$pub = (Resolve-Path $Published).Path
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory $Out | Out-Null
foreach ($f in 'layout.json', 'settings.json', 'history.json', 'apps.json') { Copy-Item "$env:LOCALAPPDATA\Launchpad\$f" $Out -ErrorAction SilentlyContinue }
Copy-Item "$env:LOCALAPPDATA\Launchpad\icons" "$Out\icons" -Recurse
$p = Start-Process "$pub\Launchpad.exe" -ArgumentList '--data', "`"$Out`"", '--soak', $Rounds -PassThru
function Gpu([string]$counter) {
  ((Get-Counter "\GPU Process Memory(*)\$counter" -ErrorAction SilentlyContinue).CounterSamples | Where-Object { $_.InstanceName -like "pid_$($p.Id)_*" } | Measure-Object CookedValue -Sum).Sum / 1MB
}
$samples = @()
while (-not $p.HasExited) {
  Start-Sleep -Seconds 10
  if ($p.HasExited) { break }
  $p.Refresh()
  $samples += [pscustomobject]@{ Seconds = [int]((Get-Date) - $p.StartTime).TotalSeconds; PrivateMB = [int]($p.PrivateMemorySize64 / 1MB); GpuCommittedMB = [int](Gpu 'Total Committed'); GpuSharedMB = [int](Gpu 'Shared Usage') }
}
'soak.csv:'
Get-Content "$Out\soak.csv"
''
'from outside, every 10 s:'
$samples | Format-Table -AutoSize | Out-String -Width 100
if ($samples) {
  $first = $samples[0]; $last = $samples[-1]
  "graphics memory: committed {0} to {1} MB (most {2}), shared in use {3} to {4} MB (most {5})" -f $first.GpuCommittedMB, $last.GpuCommittedMB, ($samples.GpuCommittedMB | Measure-Object -Maximum).Maximum, $first.GpuSharedMB, $last.GpuSharedMB, ($samples.GpuSharedMB | Measure-Object -Maximum).Maximum
}
if (Test-Path "$Out\error.log") { 'error.log:'; Get-Content "$Out\error.log" | Select-String -NotMatch '^\s+at ' }
Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
