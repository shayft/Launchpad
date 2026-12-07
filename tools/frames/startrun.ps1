param(
  # A test copy built with `dotnet publish -o <folder>`; it runs with its own data folder, never the daily one.
  [Parameter(Mandatory)][string]$Published,
  [int]$Starts = 5,
  [string]$Out = 'D:\temp\lp-times',
  # Set as LAUNCHPAD_FOLDERTEST for the copy (a temporary switch in a test build), as folderrun.ps1's -Variants does.
  [string]$Variant = '',
  # Only the starts, not Settings.
  [switch]$NoSettings
)
$env:LAUNCHPAD_FOLDERTEST = $Variant
# How long starting takes and how much memory a started copy holds (7 Dec 2026): $Starts starts of a test copy with
# copies of the daily layout, settings, apps and icons, each written to times.log by LAUNCHPAD_TIMES=1, as at sign-in
# (cloaked, nothing on screen), then once straight into Settings (its window shows: run it through waitidle.ps1).
# Prints, for each start, when the window was ready, the pages warmed and its first frame, and private memory and
# working set 15 s in; then Settings' first frame. Deletes its data folder at the end.
$ErrorActionPreference = 'Stop'
$pub = (Resolve-Path $Published).Path
$exe = Join-Path $pub 'Launchpad.exe'; $open = Join-Path $pub 'LaunchpadOpen.exe'
if (Test-Path $Out) { & $open --data $Out --quit 2>$null; Start-Sleep 2; Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory $Out | Out-Null
foreach ($f in 'layout.json', 'settings.json', 'history.json', 'apps.json') { Copy-Item "$env:LOCALAPPDATA\Launchpad\$f" $Out -ErrorAction SilentlyContinue }
Copy-Item "$env:LOCALAPPDATA\Launchpad\icons" "$Out\icons" -Recurse
$prefs = Get-Content "$env:APPDATA\Launchpad\preferences.json" -Raw | ConvertFrom-Json
$prefs.Shortcuts = @{ Open = 'Ctrl+Shift+K' }
($prefs | ConvertTo-Json -Depth 5) | Set-Content "$Out\preferences.json" -Encoding utf8
$env:LAUNCHPAD_TIMES = '1'

function Line($text, $what) { $m = $text | Select-String -SimpleMatch $what | Select-Object -First 1; if ($m) { [int](($m.Line.Trim() -split ' ')[0]) } else { $null } }

$rows = @()
for ($i = 1; $i -le $Starts; $i++) {
  Remove-Item "$Out\times.log" -ErrorAction SilentlyContinue
  $p = Start-Process $exe -ArgumentList '--data', "`"$Out`"", '--startup' -PassThru
  Start-Sleep -Seconds 15
  $p.Refresh()
  $private = [int]($p.PrivateMemorySize64 / 1MB); $ws = [int]($p.WorkingSet64 / 1MB)
  & $open --data $Out --quit; [void]$p.WaitForExit(10000)
  $t = Get-Content "$Out\times.log" -ErrorAction SilentlyContinue
  $row = [pscustomobject]@{ Start = $i; Ready = (Line $t 'window shown cloaked'); Done = (Line $t 'start done'); Pages = (Line $t 'pages visited'); PrivateMB = $private; WorkingSetMB = $ws }
  $rows += $row
  Start-Sleep -Seconds 2
}
$rows | Format-Table -AutoSize | Out-String -Width 120
"median: ready {0} ms, pages warmed {1} ms, private {2} MB, working set {3} MB" -f `
  ($rows.Ready | Sort-Object)[[int]($Starts / 2)], ($rows.Pages | Sort-Object)[[int]($Starts / 2)], ($rows.PrivateMB | Sort-Object)[[int]($Starts / 2)], ($rows.WorkingSetMB | Sort-Object)[[int]($Starts / 2)]

# Straight into Settings, three times.
$firsts = @()
for ($i = 1; $i -le $(if ($NoSettings) { 0 } else { 3 }); $i++) {
  Remove-Item "$Out\times.log" -ErrorAction SilentlyContinue
  $p = Start-Process $exe -ArgumentList '--data', "`"$Out`"", '--settings', 'General' -PassThru
  Start-Sleep -Seconds 6
  & $open --data $Out --quit; [void]$p.WaitForExit(10000)
  $firsts += (Line (Get-Content "$Out\times.log" -ErrorAction SilentlyContinue) 'settings first frame')
  Start-Sleep -Seconds 2
}
if (-not $NoSettings) { "Settings' first frame: $($firsts -join ', ') ms" }
$env:LAUNCHPAD_TIMES = ''; $env:LAUNCHPAD_FOLDERTEST = ''
if (Test-Path "$Out\error.log") { 'error.log:'; Get-Content "$Out\error.log" | Select-String -NotMatch '^\s+at ' }
Remove-Item $Out -Recurse -Force -ErrorAction SilentlyContinue
