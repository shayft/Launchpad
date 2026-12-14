param(
  # A test copy built with `dotnet publish -o <folder>`; it runs with its own data folder, never the daily one.
  [Parameter(Mandatory)][string]$Published,
  [string]$Tag = 'run',
  # Each variant runs in turn with LAUNCHPAD_FOLDERTEST set to it (for a temporary switch in a test build); outputs are tagged "$Tag$variant".
  [string[]]$Variants = @(''),
  # Record small pictures of every frame (framepix.py) instead of times only (framegaps.py).
  [switch]$Pictures,
  [string]$Folder = 'Node',
  [int]$PageDowns = 1,
  # Then the Launchpad itself opened with its shortcut and closed with Esc this many times, each recorded
  # (show1, hide1, …), with a still moment before each open, as when it is opened by hand.
  [int]$Opens = 0,
  # Only the opens: no page slide and no folder.
  [switch]$OpensOnly,
  [string]$Out = "$env:TEMP\launchpad-frames"
)
# A scripted run in a test copy with copies of the real layout, icons, settings and history: a page
# slide (PageDown), then the folder opened and closed three times, then (with -Opens) the Launchpad
# opened and closed, each motion recorded. Run it through waitidle.ps1, so nobody is using the PC. It
# sends real mouse and key input to the test copy only, and stops if anything else comes to the front.
Add-Type -Name M -Namespace FR -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint data, IntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
'@
[void][FR.M]::SetThreadDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
$UIA = [System.Windows.Automation.AutomationElement]
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
New-Item -ItemType Directory -Force $Out | Out-Null
$log = "$Out\$Tag-out.txt"; "" | Set-Content $log
function Say($t) { $t | Add-Content $log; Write-Host $t }
function MouseTo($x, $y) { [FR.M]::mouse_event(0x8001, [int](($x * 65535) / ($screen.Width - 1)), [int](($y * 65535) / ($screen.Height - 1)), 0, [IntPtr]::Zero) }
function Click { [FR.M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [FR.M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero) }
function Key([byte]$vk) { [FR.M]::keybd_event($vk, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30; [FR.M]::keybd_event($vk, 0, 2, [IntPtr]::Zero) }
# Waits while the cover window (see the opens) keeps answering Windows, so it is never shown as not responding.
function Pump([int]$ms) { $t = [Diagnostics.Stopwatch]::StartNew(); while ($t.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 } }
$exe = (Resolve-Path "$Published\Launchpad.exe").Path; $open = (Resolve-Path "$Published\LaunchpadOpen.exe").Path
$profile = "$Out\profile"
function Ours { $p = [uint32]0; [void][FR.M]::GetWindowThreadProcessId([FR.M]::GetForegroundWindow(), [ref]$p); $proc = Get-Process -Id $p -ErrorAction SilentlyContinue; $proc -and $proc.Path -eq $exe }
function Window { $UIA::FromHandle([FR.M]::GetForegroundWindow()) }
function Center($e) { $r = $e.Current.BoundingRectangle; @(($r.X + $r.Width / 2), ($r.Y + $r.Height / 2)) }
function Shot([string]$name) { $b = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $g.Dispose(); $b.Save("$Out\$name.png"); $b.Dispose(); Say "  picture $name.png" }
$py = (Get-Command python).Source
$recorder = if ($Pictures) { "$PSScriptRoot\framepix.py" } else { "$PSScriptRoot\framegaps.py" }
$freq = [System.Diagnostics.Stopwatch]::Frequency
# -Released: the action is the button let go, as a folder opens then. The icon darkening under the press before it
# isn't the motion's start; counted as one, it read as a held frame of 50-75 ms in every folder open (14 Dec 2026).
function Record([string]$name, [double]$secs, [scriptblock]$act, [switch]$Released) {
  $file = if ($Pictures) { "$Out\pix-$name.npz" } else { "$Out\fps-$name.csv" }
  $ready = "$Out\ready.txt"
  Remove-Item $file, $ready -ErrorAction SilentlyContinue
  $rec = Start-Process $py -ArgumentList "-I", "`"$recorder`"", "$secs", "`"$file`"", "`"$ready`"" -PassThru -WindowStyle Hidden
  for ($i = 0; $i -lt 50 -and -not (Test-Path $ready); $i++) { Start-Sleep -Milliseconds 100 }
  Start-Sleep -Milliseconds 250
  $at = [System.Diagnostics.Stopwatch]::GetTimestamp() * 1000.0 / $freq
  & $act
  if ($Released) { $at = [System.Diagnostics.Stopwatch]::GetTimestamp() * 1000.0 / $freq }
  if ($Pictures) { "$at" | Set-Content "$Out\pix-$name.txt" }
  # When the action was sent (the recorder's clock), so fpsreport.py can say how long the first change took.
  "$at" | Set-Content "$Out\at-$name.txt"
  $rec.WaitForExit(8000) | Out-Null
}

# A fresh profile: copies of the daily layout, settings, history and icons; its own shortcut.
& $open --data $profile --quit 2>$null; Start-Sleep 1
if (Test-Path $profile) { Remove-Item $profile -Recurse -Force }
New-Item -ItemType Directory $profile | Out-Null
foreach ($f in 'layout.json', 'settings.json', 'history.json') { Copy-Item "$env:LOCALAPPDATA\Launchpad\$f" $profile -ErrorAction SilentlyContinue }
Copy-Item "$env:LOCALAPPDATA\Launchpad\icons" "$profile\icons" -Recurse -ErrorAction SilentlyContinue
# The copy's own record of each motion (FrameLog writes it only where the file already is), printed at the end.
New-Item -ItemType File "$profile\frames.log" | Out-Null
$prefs = Get-Content "$env:APPDATA\Launchpad\preferences.json" -Raw | ConvertFrom-Json
$prefs.Shortcuts = @{ Open = 'Ctrl+Shift+K' }
($prefs | ConvertTo-Json -Depth 5) | Set-Content "$profile\preferences.json" -Encoding utf8
$p0 = New-Object FR.M+POINT; [void][FR.M]::GetCursorPos([ref]$p0)

foreach ($v in $Variants) {
  $env:LAUNCHPAD_FOLDERTEST = $v
  $tag = "$Tag$v"
  $proc = Start-Process $exe -ArgumentList "--data", "`"$profile`"", "--startup" -PassThru
  Start-Sleep -Seconds 8
  & $open --data $profile
  $until = [Environment]::TickCount64 + 15000
  while (-not (Ours) -and [Environment]::TickCount64 -lt $until) { Start-Sleep -Milliseconds 200 }
  if (-not (Ours)) { Say "${tag}: the test copy never came to the front"; & $open --data $profile --quit; continue }
  Start-Sleep -Milliseconds 1700
  MouseTo ($screen.Width * 0.97) ($screen.Height * 0.5); Start-Sleep -Milliseconds 300
  if (-not $OpensOnly) {
  Record "$tag-slide" 1.4 { Key 0x22 }
  for ($i = 1; $i -lt $PageDowns; $i++) { Key 0x22; Start-Sleep -Milliseconds 700 }
  Start-Sleep -Milliseconds 600
  $target = $null
  $all = (Window).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), $Folder))
  foreach ($e in $all) { $r = $e.Current.BoundingRectangle; if ($r.Width -gt 0 -and $r.X -ge 0 -and $r.X -lt $screen.Width) { $target = $e } }
  if (-not $target) { Say "${tag}: folder '$Folder' not found on the page" } else {
    $c = Center $target
    Say "${tag}: memory before a folder $([int]((Get-Process -Id $proc.Id).PrivateMemorySize64 / 1MB)) MB"
    for ($k = 1; $k -le 3; $k++) {
      if (-not (Ours)) { Say "${tag}: the test copy isn't in front any more; stopping"; break }
      MouseTo $c[0] $c[1]; Start-Sleep -Milliseconds 500
      Record "$tag-open$k" 1.3 { Click } -Released
      Start-Sleep -Milliseconds 300
      Record "$tag-close$k" 0.9 { Key 0x1B }
      Start-Sleep -Milliseconds 600
    }
    if (Ours) {
      MouseTo $c[0] $c[1]; Start-Sleep -Milliseconds 400; Click; Start-Sleep -Milliseconds 900
      MouseTo ($screen.Width * 0.97) ($screen.Height * 0.5); Start-Sleep -Milliseconds 300
      Shot "$tag-folder"
      Say "${tag}: memory with a folder open $([int]((Get-Process -Id $proc.Id).PrivateMemorySize64 / 1MB)) MB"
      Key 0x1B; Start-Sleep -Milliseconds 600
    }
  }
  }
  if (Ours) { Key 0x1B; Start-Sleep -Milliseconds 800 }
  # Opening and closing the Launchpad itself, after 3 s of nothing on screen each time (the display slows
  # down when nothing changes, as it does before a real open). A still, dark cover stands behind, so only
  # the Launchpad changes the screen: without it, an app animating behind (the Claude app's progress, at
  # 30 frames a second) counted as held frames in every open (7 Dec 2026).
  $cover = $null
  if ($Opens -gt 0) {
    $cover = New-Object System.Windows.Forms.Form
    $cover.FormBorderStyle = 'None'; $cover.StartPosition = 'Manual'; $cover.Bounds = $screen
    $cover.BackColor = [System.Drawing.Color]::FromArgb(28, 28, 32); $cover.ShowInTaskbar = $false; $cover.TopMost = $true; $cover.Text = 'Launchpad frames'
    $cover.Show(); $cover.Activate(); Pump 800
  }
  for ($k = 1; $k -le $Opens; $k++) {
    Pump 3000
    Record "$tag-show$k" 0.9 { & $open --data $profile }
    $until = [Environment]::TickCount64 + 2000
    while (-not (Ours) -and [Environment]::TickCount64 -lt $until) { Pump 50 }
    if (-not (Ours)) { Say "${tag}: open $k didn't bring the test copy to the front; stopping"; break }
    Pump 700
    Record "$tag-hide$k" 0.7 { Key 0x1B }
    if ($k -eq 1) { Say "${tag}: memory after opening $([int]((Get-Process -Id $proc.Id).PrivateMemorySize64 / 1MB)) MB" }
  }
  if ($cover) { $cover.Close(); $cover.Dispose() }
  & $open --data $profile --quit; Start-Sleep -Seconds 3
  Say "$tag done"
}
$env:LAUNCHPAD_FOLDERTEST = ''
[void][FR.M]::SetCursorPos($p0.X, $p0.Y)
$frames = "$profile\frames.log"; if ((Test-Path $frames) -and (Get-Item $frames).Length -gt 0) { Say "app's frames.log:"; Get-Content $frames | ForEach-Object { Say "  $_" } }
$err = "$profile\error.log"; if (Test-Path $err) { Say "app log:"; Get-Content $err | Select-String -NotMatch '^\s+at ' | ForEach-Object { Say "  $_" } } else { Say "no app log" }
