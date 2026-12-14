param([Parameter(Mandatory)][string]$Published, [string]$Root = (Join-Path $env:TEMP 'launchpad-clicks'), [string[]]$Only = @(),
  # The PC folder's test files, outside %TEMP%: Everything doesn't read Gu's Temp (since 12 Dec 2026), and typing in the
  # folder finds its subfolders' files through Everything. Deleted at the end.
  [string]$PcRoot = $(if (Test-Path 'D:\temp') { 'D:\temp\launchpad-clicks' } else { Join-Path $env:TEMP 'launchpad-clicks' }))
# Clicks, keys, the wheel, Rename and This PC search in a test copy of Launchpad (its own data folder under %TEMP%, with
# copies of the daily layout's items, settings, history and icons): one line per check, "ok" or "FAIL",
# and pictures in $Root\shots. After a review's checks of 26 Nov 2026. Run it through tools\frames\waitidle.ps1:
# it sends real mouse and key input. A full-screen shield window stands behind the test copy, keys are
# sent only while the test copy is in front, and it stops when the mouse is moved by hand.
# Written for a 2880 x 1800 screen at 175%, in English, with the plate icons.
#   pwsh -NoProfile -Command "& tools\frames\waitidle.ps1 -Test '<full path>\clicks.ps1' -Parameters @{ Published = '<folder>' }"
# -Only: some of gone, size, look, double, undo, folder, rename, admin, enter, wheel, drop, spring, turn, behind, search,
# hide, newfolder, makefolder, flow, pcfolder, pcfiles, pcprops, pcfixes, close, keys, local, addagain, ontop, editor, addfile, settings, bar, quit.
$ErrorActionPreference = 'Stop'
$pub = (Resolve-Path $Published).Path
$exe = Join-Path $pub 'Launchpad.exe'; $open = Join-Path $pub 'LaunchpadOpen.exe'
$data = Join-Path $Root 'profile'; $shots = Join-Path $Root 'shots'; $launches = Join-Path $Root 'launches.log'
$alone = '777-noop'; $inside = '888-noop'; $last = '999-noop'
# An app Windows doesn't have, at the end of the second page: faded, as an uninstalled app is for its last minute.
$goneId = 'app:Launchpad.MadeUp_0000000000000!App'; $gone = '666-gone'

Add-Type -Name M -Namespace CK -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, int data, IntPtr extra);
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
[DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr w, int c);
public delegate bool Each(IntPtr w, IntPtr l);
[DllImport("user32.dll")] static extern bool EnumWindows(Each e, IntPtr l);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr w, System.Text.StringBuilder s, int n);
public static IntPtr Find(uint pid, string cls) {
  IntPtr found = IntPtr.Zero;
  EnumWindows((w, l) => { uint p; GetWindowThreadProcessId(w, out p); if (p != pid) return true; var s = new System.Text.StringBuilder(100); GetClassNameW(w, s, 100); if (s.ToString() == cls) { found = w; return false; } return true; }, IntPtr.Zero);
  return found;
}
public static bool Shown(uint pid, string cls) { IntPtr w = Find(pid, cls); return w != IntPtr.Zero && IsWindowVisible(w); }
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out RECT r);
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
[DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
[DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr w, uint m, IntPtr a, IntPtr b);
[DllImport("user32.dll")] public static extern int GetMenuItemCount(IntPtr m);
[DllImport("user32.dll")] public static extern bool GetMenuItemRect(IntPtr w, IntPtr m, uint item, out RECT r);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMenuStringW(IntPtr m, uint item, System.Text.StringBuilder s, int n, uint flags);
// An item's words in a menu of Windows' own, without its & and its shortcut.
public static string MenuText(IntPtr m, int i) { var s = new System.Text.StringBuilder(260); GetMenuStringW(m, (uint)i, s, 260, 0x400); return s.ToString().Replace("&", "").Split('\t')[0]; }
'@
[void][CK.M]::SetThreadDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
$UIA = [System.Windows.Automation.AutomationElement]
New-Item -ItemType Directory -Force $Root, $shots | Out-Null
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$sw = $screen.Width; $sh = $screen.Height; $scale = 1.75
if ($sw -lt 2000) { 'screen size not in real pixels: not run'; return }

$script:failed = 0
function Say($t) { Write-Host $t }
function Check([bool]$good, [string]$what) { if (-not $good) { $script:failed++ }; Say ("  {0}  {1}" -f $(if ($good) { 'ok  ' } else { 'FAIL' }), $what) }
function Wanted([string]$part) { $Only.Count -eq 0 -or $Only -contains $part }
$script:expect = $null
function Guard {
  if ($script:expect) {
    $p = New-Object CK.M+POINT; [void][CK.M]::GetCursorPos([ref]$p)
    if ([Math]::Abs($p.X - $script:expect.X) -gt 4 -or [Math]::Abs($p.Y - $script:expect.Y) -gt 4) { throw "the mouse was moved by hand: stopping" }
  }
}
function Nap([int]$ms) {
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ($t.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds ([int][Math]::Min(15, [Math]::Max(1, $ms - $t.ElapsedMilliseconds))) }
}
function MouseTo($x, $y) {
  Guard
  [CK.M]::mouse_event(0x8001, [int](($x * 65535) / ($sw - 1)), [int](($y * 65535) / ($sh - 1)), 0, [IntPtr]::Zero)
  Start-Sleep -Milliseconds 20
  $p = New-Object CK.M+POINT; [void][CK.M]::GetCursorPos([ref]$p); $script:expect = $p
}
function Glide($x0, $y0, $x1, $y1, [int]$steps, [int]$ms) { for ($i = 1; $i -le $steps; $i++) { MouseTo ($x0 + ($x1 - $x0) * $i / $steps) ($y0 + ($y1 - $y0) * $i / $steps); Start-Sleep -Milliseconds $ms } }
function Down { Guard; [CK.M]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero) }
function Up { [CK.M]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero) }
function Click { Down; Start-Sleep -Milliseconds 40; Up }
function DoubleClick([int]$gap) { Down; Start-Sleep -Milliseconds 30; Up; Start-Sleep -Milliseconds $gap; Down; Start-Sleep -Milliseconds 30; Up }
function RightClick { Guard; [CK.M]::mouse_event(8, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [CK.M]::mouse_event(0x10, 0, 0, 0, [IntPtr]::Zero) }
function Wheel([int]$delta) { Guard; [CK.M]::mouse_event(0x0800, 0, 0, $delta, [IntPtr]::Zero) }
function Ours { $p = [uint32]0; [void][CK.M]::GetWindowThreadProcessId([CK.M]::GetForegroundWindow(), [ref]$p); $script:proc -and $p -eq $script:proc.Id }
# A key only ever goes to the test copy.
function Front { $h = [CK.M]::GetForegroundWindow(); $p = [uint32]0; [void][CK.M]::GetWindowThreadProcessId($h, [ref]$p); $n = (Get-Process -Id $p -ErrorAction SilentlyContinue).ProcessName; $t = try { $UIA::FromHandle($h).Current } catch { $null }; "$n, '$($t.Name)', $($t.ClassName)" }
function Key([byte]$vk) { Guard; if (-not (Ours)) { throw "the test copy isn't in front ($(Front)): no key sent" }; [CK.M]::keybd_event($vk, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30; [CK.M]::keybd_event($vk, 0, 2, [IntPtr]::Zero) }
function Shot([string]$n) { $b = New-Object System.Drawing.Bitmap $sw, $sh; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $g.Dispose(); $b.Save((Join-Path $shots "$n.png")); $b.Dispose() }
function Launches { if (Test-Path $launches) { @(Get-Content $launches).Count } else { 0 } }
function OpenPad {
  # Not while the closed test copy still holds the keyboard: it gives it back 2 s after a launch.
  $t = [Diagnostics.Stopwatch]::StartNew(); while ((Ours) -and $t.ElapsedMilliseconds -lt 4000) { Nap 100 }
  & $open --data $data
  $t.Restart(); while (-not (Ours) -and $t.ElapsedMilliseconds -lt 3000) { Nap 100 }
  # A Launchpad left open behind other windows (the 'behind' part restores it from outside, which
  # can't give it the front) is closed by that request: a second one opens it.
  if (-not (Ours)) { & $open --data $data; $t.Restart(); while (-not (Ours) -and $t.ElapsedMilliseconds -lt 10000) { Nap 100 } }
  if (-not (Ours)) { throw 'the test copy never came to the front' }
  Nap 1000
}
function ClosePad { for ($i = 0; $i -lt 4 -and (Ours); $i++) { Key 0x1B; Nap 500 }; Nap 1300 }
function GoPage([int]$page) { for ($i = 1; $i -lt $page; $i++) { Key 0x22; Nap 650 } }
function Side { MouseTo ($sw * 0.985) ($sh * 0.5); Nap 300 }
function Find([string]$name) {
  $root = $UIA::FromHandle([CK.M]::GetForegroundWindow())
  $cond = New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), $name
  foreach ($e in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) {
    $r = $e.Current.BoundingRectangle
    if ($r.IsEmpty -or $r.Width -le 0 -or $r.Height -le 0 -or $r.X -ge $sw -or $r.X + $r.Width -le 0) { continue }
    [pscustomobject]@{ Type = $e.Current.ControlType.ProgrammaticName; X = $r.X; Y = $r.Y; W = $r.Width; H = $r.Height }
  }
}
function Shown([string]$name) { @(Find $name | Where-Object Type -eq 'ControlType.Text').Count -gt 0 }
# The middle of a tile's icon and of its label, from its label (the icon sits 8 units above it).
function Tile([string]$name, [double]$minX = 0) {
  $label = Find $name | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.X -ge $minX } | Select-Object -First 1
  if (-not $label) { throw "'$name' not found" }
  [pscustomobject]@{ X = $label.X + $label.W / 2; Y = $label.Y - 8 * $scale - 72; LabelX = $label.X + $label.W / 2; LabelY = $label.Y + $label.H / 2; LabelTop = $label.Y }
}
function MenuClick([string]$word) {
  $m = Find $word | Where-Object Type -eq 'ControlType.MenuItem' | Select-Object -First 1
  if (-not $m) { throw "$word not found in the menu" }
  MouseTo ($m.X + $m.W / 2) ($m.Y + $m.H / 2); Nap 300; Click
}
# The text box with the keyboard, or nothing.
function TypingIn {
  $fe = $UIA::FocusedElement; if (-not $fe -or $fe.Current.ControlType -ne [System.Windows.Automation.ControlType]::Edit) { return }
  $r = $fe.Current.BoundingRectangle
  [pscustomobject]@{ X = $r.X; Y = $r.Y; W = $r.Width; H = $r.Height; Seen = -not $r.IsEmpty -and -not $fe.Current.IsOffscreen; Search = -not $r.IsEmpty -and $r.Y -lt 160 -and $r.Width -gt 400 }
}
function Layout { Get-Content (Join-Path $data 'layout.json') -Raw -Encoding UTF8 | ConvertFrom-Json }
# How many different tones a square of the screen shows: one for a plain background or plate.
function Tones($x, $y, [int]$size) {
  $b = New-Object System.Drawing.Bitmap $size, $size; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]($x - $size / 2), [int]($y - $size / 2), 0, 0, $b.Size); $g.Dispose()
  $tones = @{}; $sum = 0; $n = 0
  for ($i = 0; $i -lt $size; $i += 2) { for ($j = 0; $j -lt $size; $j += 2) { $c = $b.GetPixel($i, $j); $tones["$([int]($c.R / 24)),$([int]($c.G / 24)),$([int]($c.B / 24))"] = 1; $sum += 0.2126 * $c.R + 0.7152 * $c.G + 0.0722 * $c.B; $n++ } }
  $b.Dispose(); [pscustomobject]@{ Count = $tones.Count; Light = $sum / $n }
}
function NameOf([string]$part) { ((Layout).custom.PSObject.Properties | Where-Object { $_.Name -like "*$part*" } | Select-Object -First 1).Value.name }

# The test profile.
if (Test-Path $data) { & $open --data $data --quit; Start-Sleep 3; Remove-Item $data -Recurse -Force }
New-Item -ItemType Directory $data | Out-Null
Remove-Item $launches -ErrorAction SilentlyContinue
# A stand-in for Chrome, so the search bar's web search is checked without opening the real one: it notes what it was given.
$chromeLog = Join-Path $Root 'chrome.log'; $chromeStandIn = Join-Path $Root 'chrome-standin.cmd'
Set-Content $chromeStandIn ('@echo %*>>"' + $chromeLog + '"') -Encoding ascii
Remove-Item $chromeLog -ErrorAction SilentlyContinue
$env:LAUNCHPAD_CHROME = $chromeStandIn
# A stand-in Chrome profile for the bar's website guesses (8 Dec 2026): with the stand-in Chrome, Launchpad reads only this, never Gu's history.
$chromeData = Join-Path $Root 'chrome-profile'
Remove-Item $chromeData -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $chromeData | Out-Null
@'
import sqlite3, sys
d = sqlite3.connect(sys.argv[1])
d.executescript("create table urls(id integer primary key, url text, visit_count integer, typed_count integer);"
                "insert into urls(url, visit_count, typed_count) values ('https://zqxtest.com/', 9, 3);")
d.commit()
d.close()
'@ | python - (Join-Path $chromeData 'History')
$env:LAUNCHPAD_CHROME_DATA = $chromeData
$ws = New-Object -ComObject WScript.Shell
$ids = foreach ($n in $alone, $inside, $last) {
  $lnk = Join-Path $Root "$n.lnk"
  $s = $ws.CreateShortcut($lnk); $s.TargetPath = $env:ComSpec; $s.Arguments = '/c echo %time%>>"' + $launches + '"'; $s.WindowStyle = 7; $s.Save()
  "path:$lnk"
}
foreach ($f in 'settings.json', 'history.json') { Copy-Item (Join-Path $env:LOCALAPPDATA "Launchpad\$f") $data -ErrorAction SilentlyContinue }
# Gu's settings, but the wallpaper as background whatever Gu chose: the checks of the solid window behind
# expect it, as Glass has none (Gu had Glass on during the run of 4 Dec 2026). And Left Alt twice, which the
# search bar's checks send, whatever key Gu taps (Ctrl on 5 Dec 2026), without the admin-windows helper.
$sf = Join-Path $data 'settings.json'
if (Test-Path $sf) {
  $k = Get-Content $sf -Raw | ConvertFrom-Json
  $k.background = 'wallpaper'
  foreach ($set in @{ altTwice = $true; tapKey = 'alt'; adminWindows = $false }.GetEnumerator()) { $k | Add-Member -NotePropertyName $set.Key -NotePropertyValue $set.Value -Force }
  $k | ConvertTo-Json | Set-Content $sf -Encoding utf8
}
Copy-Item (Join-Path $env:LOCALAPPDATA 'Launchpad\icons') (Join-Path $data 'icons') -Recurse
$made = python (Join-Path $PSScriptRoot 'clicklayout.py') (Join-Path $env:LOCALAPPDATA 'Launchpad\layout.json') (Join-Path $data 'layout.json') (Join-Path $env:APPDATA 'Launchpad\preferences.json') (Join-Path $data 'preferences.json') $ids[0] $ids[1] $ids[2]
Say "  $made"
if (Wanted 'gone') {
  python -c "import json,sys; p=sys.argv[1]; l=json.load(open(p,encoding='utf-8')); l['pages'][1].append(sys.argv[2]); l.setdefault('custom',{})[sys.argv[2]]={'name':sys.argv[3]}; json.dump(l,open(p,'w',encoding='utf-8'),ensure_ascii=False,indent=2)" (Join-Path $data 'layout.json') $goneId $gone
}
# A folder from the PC on the second page (10 Dec 2026): two files a day apart and one older, a subfolder, a
# hidden file, and a shortcut to the logging command, the only item the check opens.
$pcDir = Join-Path $PcRoot 'pcfold-777'
if ((Wanted 'pcfolder') -or (Wanted 'pcfiles') -or (Wanted 'pcprops') -or (Wanted 'pcfixes')) {
  Remove-Item $pcDir -Recurse -Force -ErrorAction SilentlyContinue
  New-Item -ItemType Directory -Force (Join-Path $pcDir 'Sub-777') | Out-Null
  foreach ($n in 'file2-777.txt', 'file10-777.txt', 'b-777.pdf', 'Sub-777\inner-4096-777.txt', 'hidden-777.txt') { Set-Content -LiteralPath (Join-Path $pcDir $n) 'x' }
  (Get-Item -LiteralPath (Join-Path $pcDir 'hidden-777.txt')).Attributes = 'Hidden'
  $s = $ws.CreateShortcut((Join-Path $pcDir 'run-777.lnk')); $s.TargetPath = $env:ComSpec; $s.Arguments = '/c echo %time%>>"' + $launches + '"'; $s.WindowStyle = 7; $s.Save()
  $i = 3; foreach ($n in 'file2-777.txt', 'b-777.pdf', 'file10-777.txt') { (Get-Item -LiteralPath (Join-Path $pcDir $n)).LastWriteTime = (Get-Date).AddDays(-$i); $i-- }
  # A thousand files in a subfolder, for the time to show them and the memory they take.
  $many = Join-Path $pcDir 'Many-777'; New-Item -ItemType Directory -Force $many | Out-Null
  for ($i = 0; $i -lt 1000; $i++) { [IO.File]::WriteAllText((Join-Path $many ('many-{0:D4}-777.txt' -f $i)), '') }
  (Get-Item -LiteralPath (Join-Path $pcDir 'Sub-777')).LastWriteTime = (Get-Date).AddHours(-1)
  (Get-Item -LiteralPath $many).LastWriteTime = (Get-Date).AddHours(-2)
  python -c "import json,sys; p=sys.argv[1]; l=json.load(open(p,encoding='utf-8')); l['pages'][1].append('path:'+sys.argv[2]); json.dump(l,open(p,'w',encoding='utf-8'),ensure_ascii=False,indent=2)" (Join-Path $data 'layout.json') $pcDir
}
$pages = @((Layout).pages).Count

$p0 = New-Object CK.M+POINT; [void][CK.M]::GetCursorPos([ref]$p0)
$shield = New-Object System.Windows.Forms.Form
$shield.FormBorderStyle = 'None'; $shield.StartPosition = 'Manual'; $shield.Bounds = $screen; $shield.BackColor = [System.Drawing.Color]::FromArgb(28, 28, 32)
$shield.ShowInTaskbar = $false; $shield.TopMost = $true; $shield.Text = 'Launchpad check'
$note = New-Object System.Windows.Forms.Label
$note.Text = 'Checking a test copy of Launchpad (two or three minutes). Move the mouse to stop.'
$note.ForeColor = [System.Drawing.Color]::White; $note.Font = New-Object System.Drawing.Font('Segoe UI', 16); $note.AutoSize = $true; $note.Location = New-Object System.Drawing.Point(80, 80)
$shield.Controls.Add($note)
# Items dragged out of the Launchpad land on the cover (the check 'pcfiles'): what was dropped is written down.
$dropLog = Join-Path $Root 'dropped.log'; Remove-Item $dropLog -ErrorAction SilentlyContinue
try {
  $shield.AllowDrop = $true
  $shield.Add_DragEnter({ $_.Effect = [System.Windows.Forms.DragDropEffects]::Copy })
  $shield.Add_DragOver({ $_.Effect = [System.Windows.Forms.DragDropEffects]::Copy })
  $shield.Add_DragDrop({ Add-Content -LiteralPath $dropLog -Value ((@($_.Data.GetData([System.Windows.Forms.DataFormats]::FileDrop)) | ForEach-Object { $_ }) -join '|') })
  $script:canDrop = $true
} catch { $script:canDrop = $false }
$script:proc = $null
try {
  $shield.Show(); $shield.Activate(); Nap 300
  $script:proc = Start-Process $exe -ArgumentList '--data', "`"$data`"", '--startup' -PassThru
  Nap 9000

  # First, while the made-up app is still faded: after a minute it would be taken off by itself.
  if (Wanted 'gone') {
    Say 'A click on a faded app'
    OpenPad; GoPage 2; $t = Tile $gone; Side
    MouseTo $t.X $t.Y; Nap 450; $n = Launches; Click; Nap 1200; Shot 'gone-toast'
    Check ((Ours) -and (Shown 'Not installed') -and ((Launches) - $n) -eq 0) "the Launchpad stays open and says Not installed: $(Ours), $(Shown 'Not installed')"
    $b = Find 'Remove' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1
    Check ([bool]$b) 'with Remove'
    if ($b) {
      MouseTo ($b.X + $b.W / 2) ($b.Y + $b.H / 2); Nap 300; Click; Nap 2500; Shot 'gone-removed'
      $placed = @((Layout).pages | ForEach-Object { $_ })
      Check (($placed -notcontains $goneId) -and (@((Layout).removed) -contains $goneId) -and (Shown 'Removed')) "Remove takes it off, with Undo: $(Shown 'Removed')"
    }
    ClosePad
  }

  if (Wanted 'size') {
    Say 'One click on an icon'
    OpenPad; GoPage $pages; $t = Tile $alone; Side
    $before = Find $alone | Where-Object Type -eq 'ControlType.Group' | Select-Object -First 1
    MouseTo $t.X $t.Y; Nap 450
    $n = Launches; Click; Nap 2700
    Check (((Launches) - $n) -eq 1) "started once ($((Launches) - $n))"
    OpenPad; GoPage $pages; Side
    $after = Find $alone | Where-Object Type -eq 'ControlType.Group' | Select-Object -First 1
    Check ($before.W -eq $after.W -and $before.H -eq $after.H) ("the icon is as big as before: {0:N0}x{1:N0}, then {2:N0}x{3:N0}" -f $before.W, $before.H, $after.W, $after.H)
    ClosePad
  }

  if (Wanted 'look') {
    Say 'macOS look: names, pressing, the search field'
    OpenPad; Side
    $tall = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text))) | Where-Object { $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.X -ge 0 -and $r.X -lt $sw -and $r.Height -gt 22 * $scale })
    Check ($tall.Count -eq 0) "names on one line ($($tall.Count) taller)"
    $word = Find 'Search' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
    $mid = Tones ($word.X + $word.W / 2) ($word.Y + $word.H / 2) 40
    Check ([Math]::Abs($word.X + $word.W / 2 - 11 * $scale - $sw / 2) -lt 12 -and $mid.Count -gt 1) ('the word Search in the middle of the field (at {0:N0} of {1:N0})' -f ($word.X + $word.W / 2), $sw)
    Key 0x37; Nap 700; $typed = Tones ($word.X + $word.W / 2) ($word.Y + $word.H / 2) 40
    Check ($typed.Count -eq 1) "typing takes it away ($($mid.Count) tones, then $($typed.Count))"
    Key 0x1B; Nap 700; $again = Tones ($word.X + $word.W / 2) ($word.Y + $word.H / 2) 40
    Check ($again.Count -gt 1) "clearing brings it back ($($again.Count) tones)"
    GoPage $pages; $t = Tile $alone
    MouseTo $t.X $t.Y; Nap 500; $before = (Tones $t.X $t.Y 120).Light
    Down; Nap 200; $held = (Tones $t.X $t.Y 120).Light
    # Off it by more than a drag's 6 px, then Esc: nothing starts.
    $n = Launches; Glide $t.X $t.Y ($t.X - 220) ($t.Y + 60) 6 20; Nap 200; $dragged = (Tones ($t.X - 220) ($t.Y + 60) 120).Light
    Key 0x1B; Nap 200; Up; Nap 700; MouseTo $t.X $t.Y; Nap 500; $after = (Tones $t.X $t.Y 120).Light
    Check ($held -lt 0.75 * $before -and $dragged -lt 0.75 * $before -and [Math]::Abs($after - $before) -lt 3 -and ((Launches) - $n) -eq 0) ('pressed and dragged it is dark, let go as before (light {0:N0}, {1:N0}, {2:N0}, {3:N0})' -f $before, $held, $dragged, $after)
    ClosePad
  }

  if (Wanted 'double') {
    Say 'A double-click on an icon'
    foreach ($gap in 60, 110, 230) {
      OpenPad; GoPage $pages; $t = Tile $alone; MouseTo $t.X $t.Y; Nap 450
      $n = Launches; DoubleClick $gap; Nap 2700
      Check (((Launches) - $n) -eq 1) "$gap ms apart: started once ($((Launches) - $n))"
      if (Ours) { ClosePad }
    }
  }

  if (Wanted 'undo') {
    Say 'Remove an added file, then Undo'
    OpenPad; GoPage $pages; Side; Shot 'undo-before'
    $t = Tile $alone; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Remove'; Nap 1000
    $undo = Find 'Undo' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1
    if (-not $undo) { throw 'Undo not found in the toast' }
    MouseTo ($undo.X + $undo.W / 2) ($undo.Y + $undo.H / 2); Nap 300; Click; Nap 1200
    GoPage $pages; Side; $t = Tile $alone; Shot 'undo-after'
    # A blank plate is one colour; the shortcut's icon isn't.
    $b = New-Object System.Drawing.Bitmap 100, 100; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]($t.X - 50), [int]($t.Y - 50), 0, 0, $b.Size); $g.Dispose()
    $tones = @{}; for ($x = 0; $x -lt 100; $x += 2) { for ($y = 0; $y -lt 100; $y += 2) { $c = $b.GetPixel($x, $y); $tones["$([int]($c.R / 24)),$([int]($c.G / 24)),$([int]($c.B / 24))"] = 1 } }; $b.Dispose()
    Check ($tones.Count -gt 4) "its icon is back ($($tones.Count) tones in the picture)"
    ClosePad
  }

  if (Wanted 'folder') {
    Say 'Folders: one click, then a double-click'
    foreach ($name in 'Smallfold', 'Bigfold') {
      OpenPad; GoPage ($pages - 1); $f = Tile $name
      MouseTo $f.X $f.Y; Nap 450; Click; Nap 1000
      $one = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
      $title = Find $name | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale } | Select-Object -First 1
      Check ($title -and [Math]::Abs($title.X + $title.W / 2 - $sw / 2) -lt 4) "$($name)'s name large in the middle, above its panel"
      if ($name -eq 'Smallfold') { $gone = Tones $f.X $f.Y 120; Check ($gone.Count -le 8) "the page is gone behind it ($($gone.Count) tones where the folder's icon was)" }
      Key 0x1B; Nap 800
      if ($name -eq 'Smallfold') { Side; $back = Tones $f.X $f.Y 120; Check ($back.Count -gt 20) "and back once closed ($($back.Count))" }
      $closed = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
      $n = Launches
      foreach ($gap in 90, 200) {
        MouseTo $f.X $f.Y; Nap 700; DoubleClick $gap; Nap 1000
        $two = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
        $typing = TypingIn
        Check ($one -gt $closed -and $two -eq $one -and (Ours) -and $typing.Search) "$name, $gap ms apart: open after one click and after a double-click, nothing being renamed"
        Shot "folder-$name-$gap"
        if (Ours) { Key 0x1B; Nap 800 }
      }
      Check (((Launches) - $n) -eq 0) 'nothing in it started'
      ClosePad
    }
  }

  if (Wanted 'rename') {
    Say 'Rename'
    OpenPad
    Key 0x37; Nap 120; Key 0x37; Nap 120; Key 0x37; Nap 1300
    $r = Tile $alone 600; MouseTo $r.LabelX $r.LabelY; Nap 400; RightClick; Nap 800; MenuClick 'Rename'; Nap 700; Side
    $box = TypingIn; $t = Tile $alone; Shot 'rename-from-search'
    Check ($box.Seen -and -not $box.Search) ("from search, on another page: the box is on screen with the keyboard, at {0:N0},{1:N0} {2:N0}x{3:N0}; the name is at {4:N0},{5:N0}" -f $box.X, $box.Y, $box.W, $box.H, $t.LabelX, $t.LabelTop)
    Check ([Math]::Abs($box.X + $box.W / 2 - $t.LabelX) -lt 4 -and [Math]::Abs($box.Y - $t.LabelTop) -lt 2) ("on the name's own line: {0:N1} from its top" -f ($box.Y - $t.LabelTop))
    if ($box.Seen -and -not $box.Search) { Key 0x38; Nap 300; Key 0x0D; Nap 900; Check ((NameOf $alone) -eq '8') "typed and Enter: it is called '$(NameOf $alone)'" } else { Key 0x1B; Nap 300 }
    ClosePad

    OpenPad
    Key 0x38; Nap 120; Key 0x38; Nap 120; Key 0x38; Nap 1300
    $r = Tile $inside 600; MouseTo $r.LabelX $r.LabelY; Nap 400; RightClick; Nap 800; MenuClick 'Rename'; Nap 130; Shot 'rename-in-folder-growing'; Nap 900; Side
    $box = TypingIn; $t = Tile $inside; Shot 'rename-in-folder'
    Check ($box.Seen -and -not $box.Search) ("from search, inside a folder: the folder is open on its page and the box is on screen with the keyboard, at {0:N0},{1:N0} {2:N0}x{3:N0}; the name is at {4:N0},{5:N0}" -f $box.X, $box.Y, $box.W, $box.H, $t.LabelX, $t.LabelTop)
    Check ([Math]::Abs($box.X + $box.W / 2 - $t.LabelX) -lt 4 -and [Math]::Abs($box.Y - $t.LabelTop) -lt 2) 'over the name'
    if ($box.Seen -and -not $box.Search) { Key 0x39; Nap 300; Key 0x0D; Nap 900; Check ((NameOf $inside) -eq '9') "typed and Enter: it is called '$(NameOf $inside)'" } else { Key 0x1B; Nap 300 }
    ClosePad

    OpenPad; GoPage $pages
    # The name before, to compare where its letters are with the box's (8 Dec 2026: edited in place, nothing moves).
    $t = Tile '8'; MouseTo $t.X $t.Y; Nap 450; Shot 'rename-before'; RightClick; Nap 800; MenuClick 'Rename'; Nap 700; Side
    $box = TypingIn; Shot 'rename-on-page'
    Check ($box.Seen -and -not $box.Search -and [Math]::Abs($box.X + $box.W / 2 - $t.LabelX) -lt 4 -and [Math]::Abs($box.Y - $t.LabelTop) -lt 2) 'on the page in view: over the name, with the keyboard'
    if ($box.Seen -and -not $box.Search) {
      # Letters chosen with the mouse, dragged across the test item's own box: a picture to see that they show as chosen.
      MouseTo ($box.X + 2) ($box.Y + $box.H / 2); Nap 200; Down; Nap 80; MouseTo ($box.X + $box.W - 2) ($box.Y + $box.H / 2); Nap 120; Up; Nap 300; Shot 'rename-drag'
      $fe = $UIA::FocusedElement
      $chosen = try { $fe.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).GetSelection() | ForEach-Object { $_.GetText(50) } } catch { '' }
      Check ((TypingIn).Seen -and "$chosen".Length -gt 0) "letters dragged over are chosen ('$chosen'), and the box keeps the keyboard"
      # The wheel turns the page: the rename ends, and what was typed is kept.
      Key 0x35; Nap 300; MouseTo ($sw * 0.5) ($sh * 0.6); Wheel 120; Nap 900
      $box = TypingIn
      Check ($box.Search -and (NameOf $alone) -eq '5') "the page turned: the name is kept ('$(NameOf $alone)') and the search field has the keyboard"
    }
    ClosePad
  }

  if (Wanted 'enter') {
    Say 'Enter after the page turned'
    OpenPad; GoPage $pages
    Key 0x27; Nap 350; Key 0x21; Nap 900
    $n = Launches; Key 0x0D; Nap 2000
    Check (((Launches) - $n) -eq 0 -and (Ours)) "a chosen icon on a page turned away from: started $((Launches) - $n) times, still open: $(Ours)"
    if (Ours) { ClosePad }
    OpenPad; GoPage $pages
    Key 0x27; Nap 350
    $n = Launches; Key 0x0D; Nap 2700
    Check (((Launches) - $n) -eq 1) "a chosen icon in view: started $((Launches) - $n) times"
    if (Ours) { ClosePad }
  }

  if (Wanted 'wheel') {
    Say 'The wheel over a folder with three pages'
    OpenPad; GoPage ($pages - 1); $f = Tile 'Bigfold'
    $two = if (Shown '9') { '9' } else { $inside }
    MouseTo $f.X $f.Y; Nap 450; Click; Nap 1000
    if (NameOf $inside) { $two = NameOf $inside } else { $two = $inside }
    MouseTo ($sw * 0.5) ($sh * 0.5); Nap 700
    Wheel -120; Nap 700; Check ((Shown $two) -and -not (Shown $last)) 'one notch: page 2'
    Wheel -120; Nap 700; Check (Shown $last) 'one notch: page 3'
    Wheel 120; Nap 200; Wheel 120; Nap 700; Check (-not (Shown $two) -and -not (Shown $last)) 'two notches back: page 1'
    for ($i = 0; $i -lt 24; $i++) { Wheel -15; Start-Sleep -Milliseconds 14 }
    Nap 700; Check ((Shown $two) -and -not (Shown $last)) 'one touchpad-like swipe of 24 small steps: page 2, no further'
    for ($i = 0; $i -lt 24; $i++) { Wheel -15; Start-Sleep -Milliseconds 14 }
    Nap 700; Check (Shown $last) 'another: page 3'
    for ($i = 0; $i -lt 24; $i++) { Wheel 15; Start-Sleep -Milliseconds 14 }
    Nap 700; Check ((Shown $two) -and -not (Shown $last)) 'one back: page 2'
    # The first arrow key picks the first item of page 2, a test shortcut; the page turns; Enter must not open it.
    Key 0x27; Nap 400; Wheel -120; Nap 700
    $n = Launches; Key 0x0D; Nap 2000
    Check (((Launches) - $n) -eq 0 -and (Ours)) "a chosen icon on a folder page turned away from, then Enter: started $((Launches) - $n) times, still open: $(Ours)"
    if (Ours) { ClosePad }
  }

  if (Wanted 'drop') {
    Say 'The last page''s only icon dropped into a folder on the page before'
    OpenPad; GoPage ($pages - 1); $f = Tile 'Smallfold'
    Key 0x22; Nap 700
    # Apps Windows lists that the daily layout hasn't placed join the last page in the test copy: then it stays.
    $had = @((Layout).pages | ForEach-Object { @($_).Count }); $want = if ($had[-1] -eq 1) { $had.Count - 1 } else { $had.Count }
    $t = if (NameOf $alone) { Tile (NameOf $alone) } else { Tile $alone }
    MouseTo $t.X $t.Y; Nap 350; Down; Nap 150
    Glide $t.X $t.Y ($t.X + 24) $t.Y 3 40
    Glide ($t.X + 24) $t.Y 30 $t.Y 8 25
    Nap 700
    # Smallfold ends the first row: reached from above, so it doesn't move aside first.
    Glide 30 $t.Y 150 120 3 20
    Glide 150 120 ($sw - 150) 120 14 20
    Glide ($sw - 150) 120 ($sw - 150) $f.Y 3 25
    Glide ($sw - 150) $f.Y $f.X $f.Y 7 30
    # Less than the 0.65 s after which the folder opens under it.
    Nap 480; Shot 'drop-over-folder'
    Up; Nap 1500; Side; Shot 'drop-after'
    $l = Layout; $counts = @($l.pages | ForEach-Object { @($_).Count })
    Check (@($l.folders.'folder:1'.items).Count -eq 4 -and $counts -notcontains 0 -and $counts.Count -eq $want) "the folder holds $(@($l.folders.'folder:1'.items).Count), the pages $($counts -join ', ')"
    # Arrow keys past the end of what is now the last page.
    Key 0x27; Nap 150; for ($i = 0; $i -lt 6; $i++) { Key 0x28; Nap 120 }; Key 0x27; Nap 500
    ClosePad
  }

  if (Wanted 'spring') {
    Say 'An icon held over a folder: it opens, and the icon goes where it is put'
    OpenPad
    $at = @((Layout).pages | ForEach-Object { @($_).Contains('folder:1') }).IndexOf($true) + 1
    GoPage $at; $f = Tile 'Smallfold'; $had = @((Layout).folders.'folder:1'.items).Count
    # The first item of the page that isn't a folder, from the layout.
    $first = @((Layout).pages)[$at - 1][0]
    $x = 380; $y = 305
    MouseTo $x $y; Nap 400; Down; Nap 150
    Glide $x $y ($x + 30) 130 4 20; Glide ($x + 30) 130 ($f.X - 40) 130 10 20; Glide ($f.X - 40) 130 $f.X $f.Y 8 25
    Nap 1100; Shot 'spring-open'
    $title = Find 'Smallfold' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale } | Select-Object -First 1
    Check ([bool]$title) 'the folder opened under it'
    # To the first place on the panel, in the middle row of the screen.
    Glide $f.X $f.Y ($sw * 0.5) ($sh * 0.5) 8 20; Glide ($sw * 0.5) ($sh * 0.5) 300 ($sh * 0.49) 10 20
    Nap 700; Shot 'spring-inside'; Up; Nap 900
    $items = @((Layout).folders.'folder:1'.items)
    Check ($items.Count -eq $had + 1 -and $items[0] -eq $first) "it is in the folder, first ($($items.Count) items)"
    Key 0x1B; Nap 900
    # Out again: past the panel's edge the folder closes and the drag goes on over the page. Looked up
    # again, as the icons after the one that left have moved up.
    Side; $f = Tile 'Smallfold'; MouseTo $f.X $f.Y; Nap 400; Click; Nap 1000
    if (-not (Find 'Smallfold' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale })) { throw 'the folder did not open' }
    MouseTo 380 ($sh * 0.48); Nap 400; Down; Nap 150; Glide 380 ($sh * 0.48) 380 ($sh * 0.8) 12 25; Nap 700
    $still = Find 'Smallfold' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale } | Select-Object -First 1
    Shot 'spring-out'; Up; Nap 900
    $items = @((Layout).folders.'folder:1'.items)
    Check (-not $still -and $items.Count -eq $had -and @((Layout).pages | ForEach-Object { $_ }) -contains $first) "dragged out again ($($items.Count) items)"
    # Held over it, then Esc: as it was.
    Side; $f = Tile 'Smallfold'; MouseTo $x $y; Nap 400; Down; Nap 150
    Glide $x $y ($x + 30) 130 4 20; Glide ($x + 30) 130 ($f.X - 40) 130 10 20; Glide ($f.X - 40) 130 $f.X $f.Y 8 25
    $was = (Layout).pages | ConvertTo-Json -Compress; Nap 1100; Key 0x1B; Nap 300; Up; Nap 900
    $still = Find 'Smallfold' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale } | Select-Object -First 1
    Check (-not $still -and ((Layout).pages | ConvertTo-Json -Compress) -eq $was -and @((Layout).folders.'folder:1'.items).Count -eq $had) 'Esc puts it back and closes the folder'
    ClosePad
  }

  if (Wanted 'turn') {
    Say 'Motions cut short'
    # The test profile's own shortcut, Ctrl+Alt+Shift+F11.
    function Shortcut {
      Guard; if ($script:proc.HasExited) { throw 'the test copy is gone: no key sent' }
      foreach ($k in 0x11, 0x12, 0x10, 0x7A) { [CK.M]::keybd_event($k, 0, 0, [IntPtr]::Zero) }
      Start-Sleep -Milliseconds 10
      foreach ($k in 0x7A, 0x10, 0x12, 0x11) { [CK.M]::keybd_event($k, 0, 2, [IntPtr]::Zero) }
    }
    foreach ($name in 'Bigfold', 'Smallfold') {
      OpenPad; GoPage ($pages - 1); $f = Tile $name
      MouseTo $f.X $f.Y; Nap 450; $closed = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
      Click; Nap 1200; $one = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
      Key 0x1B; Nap 30; Click; Nap 1200; $two = @(Find $name | Where-Object Type -eq 'ControlType.Text').Count
      Check ($one -gt $closed -and $two -eq $one -and (Ours)) "$($name): clicked while it closes, it is open again"
      Shot "turn-$name"
      if (Ours) {
        Key 0x1B; Nap 800
        Check (@(Find $name | Where-Object Type -eq 'ControlType.Text').Count -eq $closed) 'and closes'
      }
      ClosePad
    }
    OpenPad; GoPage ($pages - 1)
    Shortcut; Nap 70; Shortcut; Nap 1000
    Check ((Ours) -and (Shown 'Smallfold')) 'the shortcut twice: it turns back, on the same page'
    Shortcut; Nap 60; Shortcut; Nap 60; Shortcut; Nap 1500
    Check (-not (Ours)) 'three times: closed'
    OpenPad
    Check ((Ours) -and -not (Shown 'Smallfold')) 'opened afresh: on the first page'
    ClosePad
  }

  if (Wanted 'behind') {
    Say 'The solid window behind the open Launchpad'
    function Behind { [CK.M]::Shown([uint32]$script:proc.Id, 'Launchpad.Backing') }
    Check (-not (Behind)) 'not there while closed'
    OpenPad; Nap 600
    Check (Behind) 'there once the Launchpad has faded in'
    Key 0x1B; Nap 60
    Check (-not (Behind)) 'hidden as the fade-out starts'
    Nap 2000; OpenPad; Nap 600
    $h = [CK.M]::GetForegroundWindow()
    # A dialog of Windows' own keeps the Launchpad open while it is minimised.
    MouseTo 70 ($sh * 0.5); Nap 400; RightClick; Nap 700; MenuClick 'Add file'; Nap 2500
    $before = Behind
    [void][CK.M]::ShowWindowAsync($h, 6); Nap 900
    Check ($before -and -not (Behind)) 'hidden when the Launchpad is minimised with a dialog open'
    [void][CK.M]::ShowWindowAsync($h, 9); Nap 900
    $dialog = [CK.M]::Find([uint32]$script:proc.Id, '#32770')
    if ($dialog -ne [IntPtr]::Zero) { [void][CK.M]::PostMessage($dialog, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero); Nap 900 }
    # The dialog gone, the Launchpad takes the keyboard back (10 Dec 2026), at times a little after.
    $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (Ours) -and $t.ElapsedMilliseconds -lt 3000) { Nap 100 }
    $back = Ours; $fe = $UIA::FocusedElement.Current
    # Its keys reach it too: nothing inside held the keyboard, and Esc did nothing (10 Dec 2026).
    if ($back) { Key 0x1B; Nap 1200 }
    Check ($back -and -not (Ours)) "the dialog closed: the Launchpad has the keyboard again ($($fe.ControlType.ProgrammaticName) '$($fe.Name)'), and Esc closes it"
    if (Ours) { ClosePad }
  }

  if (Wanted 'search') {
    Say 'This PC: 15 rows, then Show more'
    # The rows of the list that are on screen: the name each starts with, from the top.
    function Rows {
      $root = $UIA::FromHandle([CK.M]::GetForegroundWindow())
      $text = New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)
      $all = foreach ($e in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text)) {
        $r = $e.Current.BoundingRectangle
        if (-not $r.IsEmpty -and $r.Width -gt 0 -and -not $e.Current.IsOffscreen) { [pscustomobject]@{ Name = $e.Current.Name; X = $r.X; Y = $r.Y + $r.Height / 2 } }
      }
      $head = $all | Where-Object Name -eq 'This PC' | Select-Object -First 1
      # The names start in one line, 40 units in from the head (the hidden grid's names are on the page too).
      @($all | Where-Object { $_.Y -gt $head.Y + 20 -and [Math]::Abs($_.X - $head.X - 40 * $scale) -lt 3 } | Sort-Object Y)
    }
    OpenPad
    # Digits, which no input method composes.
    foreach ($k in 0x32, 0x30, 0x32, 0x36) { Key $k; Nap 100 }
    Nap 1500; Side; $rows = @(Rows); Shot 'search-first'
    Check ($rows.Count -eq 15 -and (Shown 'Show more')) "$($rows.Count) rows, Show more: $(Shown 'Show more')"
    $m = Find 'Show more' | Select-Object -First 1
    if ($m) {
      MouseTo ($m.X + $m.W / 2) ($m.Y + $m.H / 2); Nap 300; Click; Nap 1500
      $more = @(Rows); Shot 'search-more'
      Check ($more.Count -gt 15 -and -not (Shown 'Show more') -and ($more[0..14].Name -join '|') -eq ($rows.Name -join '|')) "after one press: $($more.Count) rows on screen, the first 15 as before, Show more gone: $(-not (Shown 'Show more'))"
      MouseTo ($sw * 0.5) ($sh * 0.6); Nap 200
      for ($i = 0; $i -lt 12; $i++) { Wheel -120; Nap 40 }
      Shot 'search-scrolling'
      Nap 900; $down = @(Rows); Shot 'search-scrolled'
      $gaps = for ($i = 1; $i -lt $down.Count; $i++) { [Math]::Round(($down[$i].Y - $down[$i - 1].Y) / 63) }
      Check ($down.Count -ge $more.Count - 1 -and $down[0].Name -ne $more[0].Name -and @($gaps | Where-Object { $_ -ne 1 }).Count -eq 0) "scrolled: $($down.Count) rows on screen, none missing"
      for ($i = 0; $i -lt 40; $i++) { Key 0x28; Nap 15 }
      Nap 500; Shot 'search-keys'
      # The last row: from the end of a list this long, Open in Everything is in view.
      MouseTo ($sw * 0.5) ($sh * 0.6); for ($i = 0; $i -lt 400; $i++) { Wheel -1200; Start-Sleep -Milliseconds 5 }
      Nap 900; Shot 'search-end'
      $end = Find 'Open in Everything' | Select-Object -First 1
      Check ($end -and $end.Y -gt 0 -and $end.Y -lt $sh) 'at the end: Open in Everything'
      foreach ($k in 0x08, 0x08) { Key $k; Nap 100 }
      Nap 1500; $back = @(Rows); Shot 'search-again'
      Check ($back.Count -eq 15 -and (Shown 'Show more')) "other text: $($back.Count) rows again, from the top, Show more: $(Shown 'Show more')"
    }
    Key 0x1B; Nap 500; ClosePad
  }

  # The parts below (4 Dec 2026) each stop on their own: one that fails leaves the others to run.
  function Part([string]$name, [string]$what, [scriptblock]$body) {
    if (-not (Wanted $name)) { return }
    Say $what
    try { & $body }
    catch {
      if ($_.Exception.Message -like '*moved by hand*') { throw }
      $script:failed++; Say "  FAIL  stopped: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"
      for ($i = 0; $i -lt 4 -and (Ours); $i++) { Key 0x1B; Nap 500 }
      Up; Nap 1000
    }
  }
  # Names of apps on the page in view, top left first, each shown once (not the test items or folders).
  function AppNames {
    $texts = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text))) | Where-Object { $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.X -gt 0 -and $r.X -lt $sw -and $r.Y -gt 250 -and $r.Y -lt $sh - 150 -and $_.Current.Name.Length -gt 0 -and $_.Current.Name -notin 'Smallfold', 'Bigfold', 'Search', $alone, $inside, $last })
    $names = $texts | Sort-Object { $_.Current.BoundingRectangle.Y }, { $_.Current.BoundingRectangle.X } | ForEach-Object { $_.Current.Name }
    @($names | Where-Object { @($names -eq $_).Count -eq 1 })
  }
  # Empty space whatever the page holds: the margin left of the grid (8% of the width).
  function Empty { MouseTo ($sw * 0.03) ($sh * 0.5); Nap 400 }
  # The page an item is on (1 for the first), or 0 when it is in a folder or gone.
  function PageOf([string]$id) { @((Layout).pages | ForEach-Object { @($_) -contains $id }).IndexOf($true) + 1 }
  function ClickOn($e) { MouseTo ($e.X + $e.W / 2) ($e.Y + $e.H / 2); Nap 300; Click }
  function UndoToast { $u = Find 'Undo' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1; if (-not $u) { throw 'no Undo in the toast' }; ClickOn $u; Nap 1200 }
  function Folders { @((Layout).folders.PSObject.Properties) }
  # An element of the test copy's windows, by name, through UI Automation.
  function Element([string]$name, $type = $null) {
    $cond = New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), $name
    $mine = New-Object System.Windows.Automation.PropertyCondition ($UIA::ProcessIdProperty), $script:proc.Id
    foreach ($w in $UIA::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $mine)) {
      foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)) { if (-not $type -or $e.Current.ControlType -eq $type) { return $e } }
    }
  }

  Part 'hide' 'Hide with Undo, the Hidden panel and Show' {
    OpenPad; GoPage ($pages - 1); Side
    $name = (AppNames)[0]; if (-not $name) { throw 'no app on the page' }
    $before = (Layout).pages | ConvertTo-Json -Compress -Depth 5
    # Counted from the apps the copied layout already hides (3 in Gu's on 7 Dec 2026; the check had taken it to be none).
    $wasHidden = @((Layout).hidden | Where-Object { $_ })
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Hide'; Nap 1000
    Check (@((Layout).hidden).Count -eq $wasHidden.Count + 1 -and -not (Shown $name) -and (Shown 'Hidden')) "Hide: '$name' leaves the page, listed hidden, with a toast"
    UndoToast
    Check (@((Layout).hidden | Where-Object { $_ }).Count -eq $wasHidden.Count -and ((Layout).pages | ConvertTo-Json -Compress -Depth 5) -eq $before -and (Shown $name)) 'Undo: back in its place'
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Hide'; Nap 1000
    $id = @((Layout).hidden | Where-Object { $_ -and $_ -notin $wasHidden })[0]
    Key 0x22; Nap 800; Empty; RightClick; Nap 800; MenuClick 'Hidden'; Nap 1200; Shot 'hidden-panel'
    Check (Shown $name) 'the empty-space menu opens the Hidden panel, which lists it'
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Show'; Nap 1500
    $l = Layout
    Check (@($l.hidden | Where-Object { $_ }).Count -eq $wasHidden.Count -and @(@($l.pages)[-1])[-1] -eq $id) 'Show: at the end of the last page'
    ClosePad
  }

  Part 'newfolder' 'New folder from the menu, named; Remove folder with Undo' {
    OpenPad; GoPage $pages; Side
    $had = @(Folders).Count
    Empty; RightClick; Nap 800; MenuClick 'New folder'; Nap 1300
    $box = TypingIn
    Check ($box -and $box.Seen -and -not $box.Search) 'it opens with its name box, with the keyboard'
    Key 0x36; Nap 100; Key 0x36; Nap 300; Key 0x0D; Nap 900
    $new = Folders | Where-Object { $_.Value.name -eq '66' } | Select-Object -First 1
    Check ($new -and @(Folders).Count -eq $had + 1 -and @($new.Value.items).Count -eq 0) "named 66, empty ($(@(Folders).Count) folders)"
    Key 0x1B; Nap 900; Side
    $f = Tile '66'; MouseTo $f.X $f.Y; Nap 450; RightClick; Nap 800; MenuClick 'Remove folder'; Nap 1000
    Check (-not (Folders | Where-Object Name -eq $new.Name) -and -not (Shown '66')) 'Remove folder takes it away'
    UndoToast
    Check ((Folders | Where-Object Name -eq $new.Name).Value.name -eq '66' -and (Shown '66')) 'Undo brings it back'
    ClosePad
  }

  Part 'makefolder' 'One app dropped on another makes a folder, opened to be named' {
    OpenPad; GoPage ($pages - 1); Side
    $names = AppNames; if ($names.Count -lt 2) { throw 'not two apps on the page' }
    $a = Tile $names[0]; $b = Tile $names[1]; $had = @(Folders).Count
    MouseTo $a.X $a.Y; Nap 400; Down; Nap 150
    Glide $a.X $a.Y ($a.X + 25) ($a.Y + 25) 4 20; Glide ($a.X + 25) ($a.Y + 25) $b.X $b.Y 12 25; Nap 800; Shot 'makefolder-over'
    Up; Nap 1300; Shot 'makefolder-made'
    $new = Folders | Where-Object { $_.Name -notin 'folder:1', 'folder:2' -and @($_.Value.items).Count -eq 2 } | Select-Object -First 1
    Check ($new -and @(Folders).Count -eq $had + 1) "a folder of '$($names[0])' and '$($names[1])'"
    $box = TypingIn
    Check ($box -and $box.Seen -and -not $box.Search) 'it opens with its name box'
    # Esc leaves the name as it was; the folder stays open. One of its two items dragged out of the panel:
    # the folder gives way to the other.
    Key 0x1B; Nap 700; Side
    if (-not ($new -and (Find 'Folder' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale }))) { throw 'the new folder is not open' }
    $in = Tile $names[0]
    MouseTo $in.X $in.Y; Nap 400; Down; Nap 150
    Glide $in.X $in.Y $in.X ($sh * 0.9) 14 25; Nap 900; Up; Nap 1300; Shot 'makefolder-out'
    $placed = @((Layout).pages | ForEach-Object { $_ })
    Check (-not (Folders | Where-Object Name -eq $new.Name) -and @($new.Value.items | Where-Object { $placed -contains $_ }).Count -eq 2) 'one dragged out of the two: the folder gives way, both on the page'
    ClosePad
  }

  # Gu, 9 Dec 2026: the icons after one that leaves a full page move forward from the next page.
  Part 'flow' 'Icons move forward across pages when one before them leaves: dragged to the next page, into a folder, removed' {
    OpenPad; Side
    $l = Layout; $p1 = @($l.pages[0]); $p2 = @($l.pages[1])
    if ($p1.Count -ne 48) { throw "the first page holds $($p1.Count), not 48" }
    $names = AppNames; if ($names.Count -lt 2) { throw 'not two apps on the first page' }
    # Over the right edge to the next page, and let go in its empty space.
    $a = Tile $names[0]
    MouseTo $a.X $a.Y; Nap 400; Down; Nap 150
    Glide $a.X $a.Y ($a.X + 25) ($a.Y + 25) 4 20; Glide ($a.X + 25) ($a.Y + 25) ($sw - 30) ($sh * 0.5) 16 20
    # The page turns after 0.5 s at the edge, and again after 0.8 s more: away before that.
    Nap 750; Glide ($sw - 30) ($sh * 0.5) ($sw * 0.5) ($sh * 0.78) 12 20; Nap 700; Shot 'flow-held'
    Up; Nap 1300; Shot 'flow-dropped'
    $l = Layout; $n1 = @($l.pages[0]); $n2 = @($l.pages[1]); $moved = @($p1 | Where-Object { $n1 -notcontains $_ })
    Check ($n1.Count -eq 48 -and $n1[-1] -eq $p2[0] -and $moved.Count -eq 1 -and $n2[-1] -eq $moved[0] -and $n2.Count -eq $p2.Count) "dragged to page 2: page 1 holds $($n1.Count), ending with page 2's first; it ends page 2 ($($n2.Count) there)"
    # One dropped on another on page 1: the folder takes one place, and page 2's first comes over.
    Key 0x21; Nap 900; Side
    $l = Layout; $p1 = @($l.pages[0]); $p2 = @($l.pages[1])
    $names = AppNames; $a = Tile $names[0]; $b = Tile $names[1]
    MouseTo $a.X $a.Y; Nap 400; Down; Nap 150
    Glide $a.X $a.Y ($a.X + 25) ($a.Y + 25) 4 20; Glide ($a.X + 25) ($a.Y + 25) $b.X $b.Y 12 25; Nap 800
    Up; Nap 1300; Key 0x1B; Nap 700; Key 0x1B; Nap 900; Side; Shot 'flow-folder'
    $l = Layout; $n1 = @($l.pages[0]); $made = Folders | Where-Object { $_.Name -notin 'folder:1', 'folder:2' } | Select-Object -First 1
    Check ($made -and $n1.Count -eq 48 -and $n1[-1] -eq $p2[0] -and @($l.pages[1]).Count -eq $p2.Count - 1) "put into a folder: page 1 holds $($n1.Count), ending with page 2's first"
    # Remove folder puts both back: the page's last goes on to page 2 again.
    $f = Tile 'Folder'; MouseTo $f.X $f.Y; Nap 450; RightClick; Nap 800; MenuClick 'Remove folder'; Nap 1200; Side
    $l = Layout
    Check (@($l.pages[0]).Count -eq 48 -and @($l.pages[1]).Count -eq $p2.Count -and @($l.pages[1])[0] -eq $p2[0]) 'Remove folder: both back, page 2 as before'
    # Removed from the menu, and Undo.
    $p1 = @($l.pages[0]); $p2 = @($l.pages[1])
    $names = AppNames; $t = Tile $names[0]; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Remove'; Nap 1200; Shot 'flow-removed'
    $n1 = @((Layout).pages[0])
    Check ($n1.Count -eq 48 -and $n1[-1] -eq $p2[0]) "removed: page 1 holds $($n1.Count), ending with page 2's first"
    UndoToast
    Check ((@((Layout).pages[0]) -join ',') -eq ($p1 -join ',')) 'Undo: page 1 as it was'
    ClosePad
  }

  # Gu, 11 Dec 2026: "when i drag one icon, even if i didn't move it to another page, the first icon on the next page
  # seems to be prepared to move forward, and when i let go ... the other icon seems to fly".
  Part 'samepage' "An icon dragged about its own full page and let go there: nothing comes in from under the grid, and the next page stays as it was" {
    # A part of the screen, as a picture.
    function Strip([int]$left, [int]$top, [int]$right, [int]$bottom) { $b = New-Object System.Drawing.Bitmap ($right - $left), ($bottom - $top); $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($left, $top, 0, 0, $b.Size); $g.Dispose(); $b }
    # How many of the points 8 px apart differ clearly between two such pictures.
    function Differ($x, $y) { $n = 0; for ($i = 0; $i -lt $x.Width; $i += 8) { for ($j = 0; $j -lt $x.Height; $j += 8) { $c = $x.GetPixel($i, $j); $d = $y.GetPixel($i, $j); if ([Math]::Abs($c.R - $d.R) + [Math]::Abs($c.G - $d.G) + [Math]::Abs($c.B - $d.B) -gt 60) { $n++ } } }; $n }
    OpenPad; Side
    $l = Layout; $p1 = @($l.pages[0]); $p2 = @($l.pages[1])
    if ($p1.Count -ne 48) { throw "the first page holds $($p1.Count), not 48" }
    $names = AppNames; $a = Tile $names[0]; $b = Tile $names[10]; $c = Tile $names[11]
    # Where nothing else moves when it is let go: under the lowest name on the page, and right of the last column,
    # which an icon flying off to the next page's first place crosses last, slowest (it starts under the screen's edge).
    $labels = @($names | ForEach-Object { Find $_ | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1 })
    $top = [int](($labels | ForEach-Object { $_.Y + $_.H } | Measure-Object -Maximum).Maximum + 10 * $scale)
    $right = [int](($labels | ForEach-Object { $_.X + $_.W / 2 } | Measure-Object -Maximum).Maximum + ($c.X - $b.X) / 2 + 4)
    # Held between two icons further on, so the others make room there, then let go.
    $x = ($b.X + $c.X) / 2
    MouseTo $a.X $a.Y; Nap 400; Down; Nap 150
    Glide $a.X $a.Y ($a.X + 25) ($a.Y + 25) 4 20; Glide ($a.X + 25) ($a.Y + 25) $x $b.Y 14 25; Nap 900; Shot 'samepage-held'
    Up
    $under = @(); $side = @(); $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.ElapsedMilliseconds -lt 600) { $under += Strip 0 $top $sw ($sh - 8); $side += Strip $right 0 ($sw - 4) $sh; Start-Sleep -Milliseconds 5 }
    Nap 1300; Shot 'samepage-dropped'
    $stillUnder = Strip 0 $top $sw ($sh - 8); $stillSide = Strip $right 0 ($sw - 4) $sh
    $moved = [Math]::Max(($under | ForEach-Object { Differ $_ $stillUnder } | Measure-Object -Maximum).Maximum, ($side | ForEach-Object { Differ $_ $stillSide } | Measure-Object -Maximum).Maximum)
    ($under + $side + $stillUnder + $stillSide) | ForEach-Object { $_.Dispose() }
    Check ($moved -lt 12) "let go on its own page: nothing moves under the grid or right of it ($moved points differ at most, in $($under.Count) pictures of each, under y $top and right of x $right)"
    $l = Layout; $n1 = @($l.pages[0]); $n2 = @($l.pages[1])
    Check ($n1.Count -eq 48 -and ($n2 -join ',') -eq ($p2 -join ',') -and $n1[0] -ne $p1[0]) "page 1 holds $($n1.Count) in a new order, page 2 as it was"
    ClosePad
  }

  # Gu, 10 Dec 2026: a folder from the PC opens inside, as Explorer's Details list.
  # The test folder's rows in the panel, top first: names end in -777, the extension shown or not as Explorer has it.
  function PcRows {
    $all = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text))))
    # Below the column heads: the path above names folders too.
    $head = Find 'Date modified' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
    $below = if ($head) { $head.Y + $head.H } else { 0 }
    # Above the status bar ("7 items"), the lowest of its words: a toast below ("Moved: Sub-777") is no row.
    $status = @($all | Where-Object { $_.Current.Name -match '^\d+ items?\b' -and -not $_.Current.BoundingRectangle.IsEmpty } | ForEach-Object { $_.Current.BoundingRectangle.Y } | Sort-Object)
    $above = if ($status.Count -gt 0) { $status[-1] } else { $sh }
    @($all | Where-Object { $n = $_.Current.Name; $r = $_.Current.BoundingRectangle; -not $r.IsEmpty -and $r.Width -gt 0 -and $r.X -ge 0 -and $r.X -lt $sw -and $r.Y -gt $below -and $r.Y -lt $above -and $n -match '-777(\.\w+)?$' -and $n -ne 'pcfold-777' } |
      Sort-Object { $_.Current.BoundingRectangle.Y } | ForEach-Object { ($_.Current.Name -replace '\.\w+$', '') })
  }
  function PcRow([string]$stem) {
    $all = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text))))
    $e = $all | Where-Object { ($_.Current.Name -replace '\.\w+$', '') -eq $stem -and -not $_.Current.BoundingRectangle.IsEmpty } | Select-Object -First 1
    if (-not $e) { throw "row '$stem' not found" }
    $r = $e.Current.BoundingRectangle; [pscustomobject]@{ X = $r.X + [Math]::Min(60, $r.Width / 2); Y = $r.Y + $r.Height / 2 }
  }
  function Typed([string]$text) { foreach ($c in $text.ToUpper().ToCharArray()) { Key ([byte][char]$c); Nap 90 } }
  # Keys held together (Ctrl+C), sent only while the test copy is in front; a click with keys held.
  function Chord([byte[]]$keys) {
    Guard; if (-not (Ours)) { throw "the test copy isn't in front ($(Front)): no key sent" }
    foreach ($k in $keys) { [CK.M]::keybd_event($k, 0, 0, [IntPtr]::Zero) }
    Start-Sleep -Milliseconds 40
    for ($i = $keys.Count - 1; $i -ge 0; $i--) { [CK.M]::keybd_event($keys[$i], 0, 2, [IntPtr]::Zero) }
  }
  function HeldClick([byte]$key) { Guard; [CK.M]::keybd_event($key, 0, 0, [IntPtr]::Zero); Nap 40; Click; Nap 40; [CK.M]::keybd_event($key, 0, 2, [IntPtr]::Zero) }
  # A glide that keeps the cover window answering, as a drop onto it needs.
  function DragGlide($x0, $y0, $x1, $y1, [int]$steps) { for ($i = 1; $i -le $steps; $i++) { MouseTo ($x0 + ($x1 - $x0) * $i / $steps) ($y0 + ($y1 - $y0) * $i / $steps); Nap 25 } }
  # The status line's top edge: where the panel ends, whatever it shows.
  function StatusTop { $e = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)))) | Where-Object { $_.Current.Name -match '^\d+ items?\b|^1 item' } | Select-Object -First 1; if ($e) { [int]$e.Current.BoundingRectangle.Y } else { -1 } }
  function Status { (@($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)))) | Where-Object { $_.Current.Name -match 'items?\b' } | Select-Object -First 1).Current.Name }
  Part 'pcfolder' "A folder from the PC opens inside, as Explorer's Details list: order, sorting, a subfolder and back, typing, a new file, a row's menu, a shortcut opened" {
    OpenPad; GoPage ($pages - 1); Side
    function Mb { [Math]::Round((Get-Process -Id $script:proc.Id).PrivateMemorySize64 / 1MB) }
    $mem0 = Mb
    # For comparison: a Launchpad folder opened and closed first.
    $f = Tile 'Smallfold'; MouseTo $f.X $f.Y; Nap 450; Click; Nap 1300; Key 0x1B; Nap 1000; Side; $memF = Mb
    $t = Tile 'pcfold-777'; Shot 'pc-tile'
    MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300; Side; Shot 'pc-open'
    $steps = "a Launchpad folder opened and closed $memF, the PC folder opened $(Mb)"
    $rows = PcRows
    Check (($rows -join ' ') -eq 'Many-777 Sub-777 b-777 file2-777 file10-777 run-777' -and (Shown 'Date modified')) "opened as a list by name, the folder first, 2 before 10, the hidden file left out: $($rows -join ' ')"
    $h = Find 'Date modified' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
    # Each column's head and its values start at the same place, so the head's highlight holds its text (Gu, 10 Dec 2026).
    $value = (PcRow 'b-777').Y; $dates = @(Find (Get-Item -LiteralPath (Join-Path $pcDir 'b-777.pdf')).LastWriteTime.ToString('yyyy/M/d H:mm') | Where-Object Type -eq 'ControlType.Text')
    $typeHead = Find 'Type' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1; $types = @(Find 'File folder' | Where-Object Type -eq 'ControlType.Text')
    if ($dates.Count -gt 0 -and $types.Count -gt 0) {
      Check ([Math]::Abs($dates[0].X - $h.X) -le 2 -and [Math]::Abs($types[0].X - $typeHead.X) -le 2) "heads above their values: Date modified at $($h.X), a date at $($dates[0].X); Type at $($typeHead.X), File folder at $($types[0].X)"
    } else { Say '  (the date is in another format here: the heads not compared with their values)' }
    MouseTo ($h.X + $h.W / 2) ($h.Y + $h.H / 2); Nap 500; Shot 'pc-head-hover'
    Click; Nap 900; Side; Shot 'pc-by-date'
    $rows = PcRows
    $kept = (Layout).sorts.PSObject.Properties | Where-Object { $_.Name -eq $pcDir.ToLowerInvariant() } | Select-Object -First 1
    Check (($rows -join ' ') -eq 'Sub-777 Many-777 run-777 file10-777 b-777 file2-777' -and $kept.Value -eq 'date-') "Date modified: newest first, kept for the folder ($($kept.Value)): $($rows -join ' ')"
    $steps += ", sorted $(Mb)"
    # A right-click on a head opens the columns menu and leaves the order alone (it sorted too, 11 Dec 2026); a picture of the head's highlight.
    $tHead = Find 'Type' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
    MouseTo ($tHead.X + $tHead.W / 2) ($tHead.Y + $tHead.H / 2); Nap 500; Shot 'pc-head-type'
    RightClick; Nap 800; $colMenu = @(Find 'Date created').Count -gt 0
    Key 0x1B; Nap 500; Side
    $keptSort = ((Layout).sorts.PSObject.Properties | Where-Object { $_.Name -eq $pcDir.ToLowerInvariant() } | Select-Object -First 1).Value
    Check ($colMenu -and ((PcRows) -join ' ') -eq 'Sub-777 Many-777 run-777 file10-777 b-777 file2-777' -and $keptSort -eq 'date-') "a right-click on a head: the columns menu ($colMenu), the order left alone ($keptSort)"
    # One click picks a row, as in Explorer; a double-click opens it (Gu, 11 Dec 2026).
    $r = PcRow 'Sub-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 900; $picked = Status
    Check ((@(PcRows) -contains 'Sub-777') -and $picked -match '1 selected') "one click picks a folder and leaves it shown ($picked)"
    DoubleClick 120; Nap 1100; Side; Shot 'pc-sub'
    $steps += ", subfolder $(Mb)"
    Check ((((PcRows) -join ' ') -eq 'inner-4096-777') -and (Shown 'Sub-777')) "into the subfolder, its name in the path above: $((PcRows) -join ' ')"
    Key 0x08; Nap 1000
    Check (@(PcRows) -contains 'Sub-777') 'Backspace: back up'
    # Back up, the folder come from has only the keys' outline (11 Dec 2026): none picked, Delete leaves it, Enter opens it.
    $outlined = Status
    Key 0x2E; Nap 1200; $kept = Test-Path -LiteralPath (Join-Path $pcDir 'Sub-777')
    Key 0x0D; Nap 1100; $into = ((PcRows) -join ' ') -eq 'inner-4096-777'
    Check ($outlined -notmatch 'selected' -and $kept -and $into) "the folder come back from only outlined: none picked ($outlined), Delete leaves it ($kept), Enter opens it ($into)"
    Key 0x08; Nap 1000
    $r = PcRow 'Sub-777'; MouseTo $r.X $r.Y; Nap 300; DoubleClick 120; Nap 1100
    # The mouse's back button (XBUTTON1).
    Guard; [CK.M]::mouse_event(0x80, 0, 0, 1, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [CK.M]::mouse_event(0x100, 0, 0, 1, [IntPtr]::Zero); Nap 1000
    Check (@(PcRows) -contains 'Sub-777') "the mouse's back button: back up"
    # Forward to a folder gone since: the history keeps it, so Forward goes there once it is back (a failed read lost it, 11 Dec 2026).
    Rename-Item -LiteralPath (Join-Path $pcDir 'Sub-777') 'Sub-777-away' -ErrorAction Stop; Nap 1200
    Chord @(0x12, 0x27); Nap 1200; $stayed = ((PcRows) -join ' ') -ne 'inner-4096-777'
    Rename-Item -LiteralPath (Join-Path $pcDir 'Sub-777-away') 'Sub-777' -ErrorAction Stop; Nap 1500
    Chord @(0x12, 0x27); Nap 1200; $fwd = ((PcRows) -join ' ') -eq 'inner-4096-777'
    Check ($stayed -and $fwd) "Alt+Right to a folder gone since: stays where it is ($stayed); once it is back, Alt+Right goes into it ($fwd)"
    Key 0x08; Nap 1000
    # A name being typed in a second tab, the tab closed by its ×: the panel goes on working (it stopped, 11 Dec 2026).
    function Edits { @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Edit))) | Where-Object { -not $_.Current.BoundingRectangle.IsEmpty }).Count }
    $names0 = @(Find 'pcfold-777' | Where-Object Type -eq 'ControlType.Text').Count
    # A second tab on the folder: a middle click on its own part of the path, then Ctrl+Tab to it. (Ctrl+T opens This
    # PC, checked in 'pcfiles'; visited here, This PC's first reading landed in the memory measured below.) The left
    # pane lists it no more, as it isn't pinned (12 Dec 2026).
    $head = Find 'Name' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
    $nav = Find 'pcfold-777' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.Y -lt $head.Y } | Sort-Object Y | Select-Object -Last 1
    MouseTo ($nav.X + $nav.W / 2) ($nav.Y + $nav.H / 2); Nap 300; Guard; [CK.M]::mouse_event(0x20, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [CK.M]::mouse_event(0x40, 0, 0, 0, [IntPtr]::Zero); Nap 1200
    Chord @(0x11, 0x09); Nap 1200
    $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 500; $edits0 = Edits
    Key 0x71; Nap 800; $renaming = (Edits) -gt $edits0; Shot 'pc-tab-rename'
    # The tabs are the row with two of the folder's names; the front one, the new tab, is the right one, its × right of its name.
    $tabs = @(Find 'pcfold-777' | Where-Object Type -eq 'ControlType.Text' | Group-Object { [Math]::Round($_.Y / 6) } | Where-Object Count -ge 2 | Select-Object -First 1 | ForEach-Object Group | Sort-Object X)
    if ($tabs.Count -ge 2) { $n = $tabs[-1]; MouseTo ($n.X + $n.W + 18 * $scale) ($n.Y + $n.H / 2); Nap 400; Click; Nap 1100 }
    $names1 = @(Find 'pcfold-777' | Where-Object Type -eq 'ControlType.Text').Count
    Key 0x28; Nap 500; $works = (Status) -match '1 selected'; $rows = @(PcRows).Count
    Check ($renaming -and $tabs.Count -ge 2 -and $names1 -eq $names0 -and $works -and $rows -eq 6) "renaming in the last tab, closed by its ×: renaming ($renaming), the tab gone ($names0 names, then $names1), the keys still pick ($works), $rows rows"
    Key 0x1B; Nap 400
    # Digits, which no input method composes.
    Typed '10'; Nap 700; Shot 'pc-typed'
    $typed = @(PcRows)
    Check ($typed[0] -eq 'file10-777' -and $typed -notcontains 'file2-777' -and $typed -contains 'many-0010-777') "typing filters the folder, its own matches first, then its subfolders': $($typed[0..2] -join ' ')…"
    $steps += ", typed $(Mb)"
    Key 0x1B; Nap 600
    if (Get-Process Everything -ErrorAction SilentlyContinue) {
      Typed '4096'; Nap 1800; Shot 'pc-typed-deep'
      Check (@(PcRows) -contains 'inner-4096-777' -and (Shown 'Folder')) "and its subfolders through Everything, with a Folder column: $((PcRows) -join ' ')"
      Key 0x1B; Nap 600
    } else { Say '  (Everything is not running: matches in subfolders not checked)' }
    Check (@(PcRows).Count -eq 6) 'Esc: what was typed goes, the folder stays open'
    Set-Content -LiteralPath (Join-Path $pcDir 'new-777.txt') 'x'; Nap 1600; Shot 'pc-new'
    Check (@(PcRows) -contains 'new-777') 'a file made while it is open shows'
    $steps += ", Everything $(Mb), new file $(Mb)"
    # A right-click with nothing picked: the folder's own menu, even on a row (Gu, 11 Dec 2026).
    $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; RightClick; Nap 800; Shot 'pc-folder-menu'
    $folderMenu = (@(Find 'Paste' | Where-Object Type -eq 'ControlType.MenuItem').Count -gt 0) -and -not (Find 'Copy to…')
    Key 0x1B; Nap 500
    Check $folderMenu "a right-click on a row with nothing picked: the folder's own menu"
    # Picked with one click, its own menu.
    Click; Nap 400; RightClick; Nap 800; Shot 'pc-menu'
    $steps += ", menu $(Mb)"
    Check ((Find 'Copy to…') -and (Find 'Send to') -and (Find 'Cut') -and -not (Find 'Show more options') -and -not (Find 'Add to Launchpad')) "a row's menu, as Gu chose it (12 Dec 2026): Cut among its icons, Copy to and Send to; no Show more options or Add to Launchpad"
    Key 0x1B; Nap 500; $menuGone = -not (Find 'Copy to…'); Shot 'pc-esc1'
    # The next lets go of the row the menu was for, the one after closes the panel.
    Key 0x1B; Nap 400; Key 0x1B; Nap 900; Shot 'pc-esc2'
    Check ($menuGone -and -not (Shown 'Date modified') -and (Ours)) "Esc closes the menu, then lets go of the row, then closes the panel; the Launchpad stays (menu gone: $menuGone, list shown: $(Shown 'Date modified'), in front: $(Ours))"
    $mem1 = Mb
    # A thousand files: the time from the click until their first rows show (UI Automation's own delay
    # included), the end reached with the wheel, and the memory taken while open and after closing.
    Side; $t = Tile 'pcfold-777'; MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300
    $r = PcRow 'Many-777'; MouseTo $r.X $r.Y; Nap 300
    $watch = [Diagnostics.Stopwatch]::StartNew(); DoubleClick 120
    while ($watch.ElapsedMilliseconds -lt 3000 -and @(PcRows)[0] -ne 'many-0000-777') { Start-Sleep -Milliseconds 15 }
    $ms = $watch.ElapsedMilliseconds; Nap 500; Shot 'pc-many'
    MouseTo ($sw * 0.5) ($sh * 0.5); for ($i = 0; $i -lt 80; $i++) { Wheel -1200; Start-Sleep -Milliseconds 10 }
    Nap 900; Shot 'pc-many-end'; $mem2 = Mb
    # The scroll bar has room of its own, right of the sizes (it covered them, 11 Dec 2026).
    $all = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))
    $bars = @($all | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ScrollBar } | ForEach-Object { $_.Current.BoundingRectangle } | Where-Object { -not $_.IsEmpty -and $_.Height -gt $_.Width * 3 })
    $sizeRight = (@($all | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text -and $_.Current.Name -match '^[\d,]+ KB$' -and -not $_.Current.BoundingRectangle.IsEmpty } | ForEach-Object { $_.Current.BoundingRectangle.Right }) | Measure-Object -Maximum).Maximum
    if ($bars.Count -gt 0 -and $sizeRight) {
      $barLeft = ($bars | Sort-Object X | Select-Object -Last 1).X
      Check ($sizeRight -le $barLeft) "the scroll bar has room of its own: the sizes end at $sizeRight, the bar starts at $barLeft"
    } else { Say "  (no scroll bar or sizes found: its room not checked)" }
    Check (@(PcRows) -contains 'many-0999-777') "1,000 files: the first rows in $ms ms (with UI Automation's delay), the last reached with the wheel"
    Key 0x1B; Nap 1500; $mem3 = Mb
    # The same twice more: what the first times took (WinUI's drawn text, This PC's first search) is taken once, not each
    # time. Once, but not always at the first: since a scroll fills only the rows that moved (14 Dec 2026), WinUI takes
    # its drawn text's memory at the second time through (four browses: 207, 239, 244, 248 MB; before, 253, 258, 260,
    # 266), so the third is compared with the second.
    $again = @()
    for ($round = 2; $round -le 3; $round++) {
      Side; $t = Tile 'pcfold-777'; MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300
      $r = PcRow 'Many-777'; MouseTo $r.X $r.Y; Nap 300; DoubleClick 120; Nap 1200
      MouseTo ($sw * 0.5) ($sh * 0.5); for ($i = 0; $i -lt 80; $i++) { Wheel -1200; Start-Sleep -Milliseconds 10 }
      Nap 900; Key 0x1B; Nap 1500; $again += Mb
    }
    $mem4, $mem5 = $again
    Say "  memory (private): $mem0 MB before, $mem1 MB after the first folder, $mem2 MB with 1,000 rows, $mem3 MB once closed, $mem4 MB after the same again, $mem5 MB after a third time"
    Say "  step by step: $steps"
    Check ($mem5 - $mem4 -le 10) "the 1,000 files browsed a third time take no more memory ($($mem5 - $mem4) MB more)"
    Side; $t = Tile 'pcfold-777'; MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300
    $n = Launches; $r = PcRow 'run-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 900
    $one = (Launches) - $n; $stays = Ours
    DoubleClick 120; Nap 1500
    # Closed: the solid window behind it is hidden (it stays the window in front until another takes it).
    Check ($one -eq 0 -and $stays -and ((Launches) - $n) -eq 1 -and -not [CK.M]::Shown([uint32]$script:proc.Id, 'Launchpad.Backing')) "a shortcut in it: one click opens nothing ($one, Launchpad in front: $stays); a double-click opened it once, and the Launchpad closed ($((Launches) - $n))"
    Remove-Item -LiteralPath (Join-Path $pcDir 'new-777.txt') -ErrorAction SilentlyContinue
  }

  # Gu, 10 Dec 2026: Explorer's functions in a PC folder, on the test folder's own files only.
  Part 'pcfiles' "Explorer's functions in a PC folder: New folder named in place, copy and paste, delete and Undo, picking several and with a box, back and forward, tabs, dragging onto a folder, the preview pane, groups, Windows' own menu, dragging out" {
    # In a submenu: the rightmost of the entries so named (Sort by's own list has a Size too).
    function LastMenuItem([string]$word) {
      $m = Find $word | Where-Object Type -eq 'ControlType.MenuItem' | Sort-Object X | Select-Object -Last 1
      if (-not $m) { throw "$word not found in the menu" }
      ClickOn $m
    }
    function Texts([string]$name) { @(Find $name | Where-Object Type -eq 'ControlType.Text').Count }
    # A click on the empty row below the last lets go of what is picked, as in Explorer (Esc with nothing picked closes the panel).
    function LetGo { $n = @(PcRows); $l = PcRow $n[-1]; $p = PcRow $n[-2]; MouseTo ($l.X + 260) ($l.Y + ($l.Y - $p.Y)); Nap 250; Click; Nap 400 }
    # Ctrl+C and Cut below fill the clipboard: the text that was there is put back at the end.
    $keptText = if ([System.Windows.Forms.Clipboard]::ContainsText()) { [System.Windows.Forms.Clipboard]::GetText() } else { $null }
    try {
      OpenPad; GoPage ($pages - 1); Side
      $t = Tile 'pcfold-777'; MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300; Side; Shot 'pcf-open'
      # New, New folder: named 4242 where it is.
      $new = Find 'New' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
      ClickOn $new; Nap 900; Shot 'pcf-new-menu'; MenuClick 'New folder'; Nap 1500; Shot 'pcf-new'
      foreach ($k in 0x34, 0x32, 0x34, 0x32) { Key $k; Nap 80 }
      Key 0x0D; Nap 1300
      Check (Test-Path -LiteralPath (Join-Path $pcDir '4242')) "New folder, named in place: 4242"
      LetGo
      # Ctrl+click picks; Ctrl+C, Ctrl+V: a copy beside it, picked.
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; HeldClick 0x11; Nap 500
      Chord @(0x11, 0x43); Nap 400; Chord @(0x11, 0x56); Nap 1800
      $copy = Join-Path $pcDir 'b-777 - Copy.pdf'
      Check (Test-Path -LiteralPath $copy) 'Ctrl+C, Ctrl+V: a copy beside it, "b-777 - Copy"'
      # Delete: to the Recycle Bin; Undo in the toast: back.
      Key 0x2E; Nap 1500; $gone = -not (Test-Path -LiteralPath $copy); Shot 'pcf-deleted'
      UndoToast; Nap 800
      Check ($gone -and (Test-Path -LiteralPath $copy)) "Delete: to the Recycle Bin ($gone); Undo: back ($(Test-Path -LiteralPath $copy))"
      Remove-Item -LiteralPath $copy -ErrorAction SilentlyContinue; Nap 800
      # Ctrl+click picks several, the status bar counting them; Esc lets them go.
      LetGo
      $a = PcRow 'file2-777'; MouseTo $a.X $a.Y; Nap 300; HeldClick 0x11; Nap 300
      $b = PcRow 'file10-777'; MouseTo $b.X $b.Y; Nap 300; HeldClick 0x11; Nap 600
      $two = Status
      Key 0x1B; Nap 400
      Check ($two -match '2 selected' -and (Status) -notmatch 'selected') "Ctrl+click: two picked ($two); Esc lets them go"
      # A box drawn from the empty space below the rows, up over the last two.
      $names = @(PcRows); $last = PcRow $names[-1]; $rh = $last.Y - (PcRow $names[-2]).Y; $x = $last.X + 260
      MouseTo $x ($last.Y + $rh); Nap 300; Down; Nap 100; DragGlide $x ($last.Y + $rh) $x ($last.Y - $rh * 0.7) 8; Nap 300; Shot 'pcf-box'; Up; Nap 500
      $boxed = Status
      Key 0x1B; Nap 300
      Check ($boxed -match '2 selected') "a box drawn from the empty space picks the rows it touches ($boxed)"
      # Into Sub-777, then Alt+Left back and Alt+Right forward.
      $r = PcRow 'Sub-777'; MouseTo $r.X $r.Y; Nap 300; DoubleClick 120; Nap 1200
      $in = @(PcRows) -join ' '
      Chord @(0x12, 0x25); Nap 1100; $back = @(PcRows) -contains 'Sub-777'
      Chord @(0x12, 0x27); Nap 1100; $fwd = @(PcRows) -join ' '
      Check ($in -eq 'inner-4096-777' -and $back -and $fwd -eq 'inner-4096-777') "Alt+Left: back ($back); Alt+Right: forward ($fwd)"
      Chord @(0x12, 0x25); Nap 1100
      # Ctrl+T: a second tab, on This PC (Gu, 12 Dec 2026), the panel as tall as before; Ctrl+W closes it.
      $pcBefore = @(Find 'This PC' | Where-Object Type -eq 'ControlType.Text').Count
      Chord @(0x11, 0x54); Nap 1300; $tabsNow = @(Find 'Close tab' | Where-Object W -gt 0).Count; $pcNow = @(Find 'This PC' | Where-Object Type -eq 'ControlType.Text').Count; $endNow = StatusTop; Shot 'pcf-tabs'
      # Ctrl+Tab to the first tab: the panel ends where it did on This PC; Ctrl+Tab back to This PC's tab.
      Chord @(0x11, 0x09); Nap 900; $endFirst = StatusTop
      Chord @(0x11, 0x09); Nap 900
      Chord @(0x11, 0x57); Nap 1000; $tabsAfter = @(Find 'Close tab' | Where-Object W -gt 0).Count; $rowsAfter = @(PcRows).Count
      Check ($tabsNow -eq 2 -and $pcNow -gt $pcBefore -and $tabsAfter -eq 0 -and $rowsAfter -ge 6) "Ctrl+T: a second tab ($tabsNow) on This PC ($pcBefore, then $pcNow names); Ctrl+W closes it ($tabsAfter tabs shown, $rowsAfter rows)"
      Check ($endNow -gt 0 -and $endNow -eq $endFirst) "the panel keeps its size between the tabs: it ends at $endNow on This PC, $endFirst in the folder"
      # Dragged onto a folder: moved into it; Ctrl+Z: back.
      $f = PcRow 'file2-777'; $to = PcRow 'Sub-777'
      MouseTo $f.X $f.Y; Nap 300; Down; Nap 120; DragGlide $f.X $f.Y $to.X $to.Y 14; Nap 500; Shot 'pcf-drag'; Up; Nap 1800
      $moved = Test-Path -LiteralPath (Join-Path $pcDir 'Sub-777\file2-777.txt')
      Chord @(0x11, 0x5A); Nap 1600
      Check ($moved -and (Test-Path -LiteralPath (Join-Path $pcDir 'file2-777.txt'))) "dragged onto a folder: moved into it ($moved); Ctrl+Z: moved back"
      # Alt+P: the preview pane, with the picked file in it.
      LetGo
      $before = Status
      Chord @(0x12, 0x50); Nap 700
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; HeldClick 0x11; Nap 1200; Shot 'pcf-preview'
      $inPane = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text))) | Where-Object { $_.Current.Name -like 'b-777*' -and -not $_.Current.BoundingRectangle.IsEmpty }).Count
      Chord @(0x12, 0x50); Nap 700
      Check ($inPane -ge 2) "Alt+P: the preview pane shows the picked file ($inPane names; before: $before; after: $(Status))"
      LetGo
      # Group by Size, from the command bar's Group by (Gu, 12 Dec 2026): Explorer's size groups; then none again.
      $group = Find 'Group by' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
      ClickOn $group; Nap 800; Shot 'pcf-group-menu'; LastMenuItem 'Size'; Nap 1000; Shot 'pcf-groups'
      $grouped = (Shown 'Tiny (0 – 16 KB)') -or (Shown 'Empty')
      ClickOn (Find 'Group by' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1); Nap 800; LastMenuItem 'None'; Nap 800
      Check ($group -and $grouped) "Group by in the command bar; by Size: Explorer's size groups"
      # Right-click on the empty space below the rows (Gu, 11 Dec 2026): with nothing picked, the folder's own menu;
      # with a row picked, that row's menu.
      LetGo
      $n = @(PcRows); $l = PcRow $n[-1]; $p = PcRow $n[-2]; $below = @(($l.X + 260), ($l.Y + ($l.Y - $p.Y)))
      MouseTo $below[0] $below[1]; Nap 300; RightClick; Nap 900; Shot 'pcf-space-menu'
      $spaceMenu = @(Find 'Paste' | Where-Object Type -eq 'ControlType.MenuItem').Count -gt 0 -and @(Find 'Select all' | Where-Object Type -eq 'ControlType.MenuItem').Count -eq 0 -and @(Find 'Refresh' | Where-Object Type -eq 'ControlType.MenuItem').Count -eq 0 -and @(Find 'Sort by' | Where-Object Type -eq 'ControlType.MenuItem').Count -eq 0 -and @(Find 'View' | Where-Object Type -eq 'ControlType.MenuItem').Count -eq 0
      Key 0x1B; Nap 600
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 500
      MouseTo $below[0] $below[1]; Nap 300; RightClick; Nap 900
      $itemMenu = [bool](Find 'Copy to…')
      Key 0x1B; Nap 600
      Check ($spaceMenu -and $itemMenu) "right-click on empty space: the folder's own menu with nothing picked, without Sort by, View or Refresh ($spaceMenu), the picked row's menu with one ($itemMenu)"
      # The left pane: a right-click on a pinned folder (Desktop, of the test copy's own list) gives its own menu and goes nowhere (Gu, 12 Dec 2026).
      Key 0x1B; Nap 600
      $headNow = Find 'Name' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1
      $navItem = Find 'Desktop' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.X -lt $headNow.X - 10 } | Select-Object -First 1
      $rowsBefore = @(PcRows) -join ' '
      MouseTo ($navItem.X + $navItem.W / 2) ($navItem.Y + $navItem.H / 2); Nap 400; RightClick; Nap 1000; Shot 'pcf-nav-menu'
      $navMenu = (Find 'Open in new tab') -and (Find 'Copy to…') -and ((@(PcRows) -join ' ') -eq $rowsBefore)
      Key 0x1B; Nap 600
      Check $navMenu "a right-click on the left pane's folder: its own menu (Open in new tab, Copy to), and the list stays as it was"
      # The row's menu as Gu chose it (12 Dec 2026): no More, no Show more options; Windows' Send to filled from its menu.
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 900
      Shot 'pcf-item-menu'
      $flat = -not (Find 'More' | Where-Object { $_.Y -gt $r.Y }) -and (Find 'Copy to…') -and (Find 'Create shortcut') -and -not (Find 'Restore previous versions') -and -not (Find 'Show more options') -and -not (Find 'Add to Launchpad')
      Check $flat "a row's menu: Copy to and Create shortcut on its first page; no More, Restore previous versions, Add to Launchpad or Show more options"
      # Send to, read from Windows' menu in the helper (about a second), then its Compressed (zipped) folder, on the test file.
      $send = Find 'Send to' | Select-Object -First 1
      MouseTo ($send.X + $send.W / 2) ($send.Y + $send.H / 2); Nap 400; Click
      $zipItem = $null; $t = [Diagnostics.Stopwatch]::StartNew()
      while (-not $zipItem -and $t.ElapsedMilliseconds -lt 5000) { Nap 200; $zipItem = Find 'Compressed (zipped) folder' | Where-Object Type -eq 'ControlType.MenuItem' | Select-Object -First 1 }
      $filled = $t.ElapsedMilliseconds; Shot 'pcf-send-to'
      $zip = Join-Path $pcDir 'b-777.zip'
      if ($zipItem) { ClickOn $zipItem; $t.Restart(); while (-not (Test-Path -LiteralPath $zip) -and $t.ElapsedMilliseconds -lt 8000) { Nap 200 } }
      Nap 600; $listed = @(PcRows | Where-Object { $_ -eq 'b-777' }).Count
      Check ($zipItem -and (Test-Path -LiteralPath $zip) -and (Ours) -and $listed -eq 2) "Send to, from Windows' menu ($filled ms to fill), Compressed (zipped) folder: b-777.zip made beside it, listed ($listed rows named b-777), the Launchpad still open"
      Remove-Item -LiteralPath $zip -ErrorAction SilentlyContinue; Nap 1000
      LetGo
      # Dragged out of the panel: the Launchpad steps aside, and the file lands where it is let go (on the cover, here).
      if ($script:canDrop) {
        $r = PcRow 'run-777'; MouseTo $r.X $r.Y; Nap 300; Down; Nap 120
        DragGlide $r.X $r.Y 80 ($sh * 0.5) 24; Nap 900; DragGlide 80 ($sh * 0.5) 110 ($sh * 0.55) 6; Nap 600; Up; Nap 1800
        $dropped = if (Test-Path $dropLog) { (Get-Content $dropLog -Raw).Trim() } else { '' }
        Check ($dropped -match 'run-777' -and -not [CK.M]::Shown([uint32]$script:proc.Id, 'Launchpad.Backing')) "dragged out: the Launchpad stepped aside, and the file was dropped ($dropped)"
      } else { Say '  (the cover takes no drops in this PowerShell: dragging out not checked)' }
      ClosePad
      Remove-Item -LiteralPath (Join-Path $pcDir '4242') -Recurse -Force -ErrorAction SilentlyContinue
    }
    finally {
      if ($null -ne $keptText) { [System.Windows.Forms.Clipboard]::SetText($keptText) }
    }
  }

  # Gu, 12 Dec 2026: Text Document in New, the whole path when it fits, the left pane as Gu's own list, and Properties
  # inside the Launchpad. Only the test folder's files are changed, and only the test copy's own list of pins.
  Part 'pcprops' "PC folder panel: Text Document in New, the whole path, the left pane pinned, unpinned and reordered, Properties inside the Launchpad (a file's General and Details, a folder counted, a shortcut, a rename, the folder's own)" {
    # Left-pane entries are left of the list's Name head.
    function NavItem([string]$name) { $h = Find 'Name' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1; Find $name | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.X -lt $h.X - 10 } | Select-Object -First 1 }
    function PinNames { @((Layout).sidebar | Where-Object { $_ } | ForEach-Object { Split-Path $_ -Leaf }) }
    function RowProperties([string]$stem) {
      $r = PcRow $stem; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 900
      ClickOn (Find 'Properties' | Select-Object -First 1); Nap 1300
    }
    OpenPad; GoPage ($pages - 1); Side
    $t = Tile 'pcfold-777'; MouseTo $t.X $t.Y; Nap 450; Click; Nap 1300; Side; Shot 'pcp-open'
    # New: a text document, even where Windows' own entry for it is missing (as on Gu's PC).
    ClickOn (Find 'New' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1); Nap 900; Shot 'pcp-new'
    $text = @(Find 'Text Document' | Where-Object Type -eq 'ControlType.MenuItem').Count -gt 0
    Key 0x1B; Nap 500
    Check $text 'New lists Text Document'
    # The path: every part while there is room, no "…".
    $up = Split-Path $pcDir
    $whole = (Shown (Split-Path (Split-Path $up) -Leaf)) -and (Shown (Split-Path $up -Leaf)) -and -not (Shown '…')
    Check $whole "the path shows every part, with no …"
    # The left pane: the opened folder isn't in it unless pinned; This PC is marked for a folder on its drives (pictured).
    Check (-not (NavItem 'pcfold-777')) "the left pane doesn't list the opened folder"
    # Pinned from a folder's menu, then unpinned from its own menu in the pane.
    $r = PcRow 'Sub-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 900
    ClickOn (Find 'Pin to sidebar' | Select-Object -First 1); Nap 1500; Shot 'pcp-pinned'
    $navSub = NavItem 'Sub-777'; $kept = (PinNames) -contains 'Sub-777'; $unpinned = $false
    if ($navSub) {
      MouseTo ($navSub.X + $navSub.W / 2) ($navSub.Y + $navSub.H / 2); Nap 300; RightClick; Nap 900
      ClickOn (Find 'Unpin from sidebar' | Select-Object -First 1); Nap 1500
      $unpinned = -not (NavItem 'Sub-777') -and -not ((PinNames) -contains 'Sub-777')
    }
    Check ($navSub -and $kept -and $unpinned) "Pin to sidebar from a folder's menu: in the left pane and kept ($kept); Unpin from its menu there: gone ($unpinned)"
    # The first pinned folder dragged down one place, then back.
    $pins = PinNames
    if ($pins.Count -ge 2) {
      $a = NavItem $pins[0]; $b = NavItem $pins[1]
      MouseTo ($a.X + 20) ($a.Y + $a.H / 2); Nap 300; Down; Nap 120; DragGlide ($a.X + 20) ($a.Y + $a.H / 2) ($a.X + 20) ($b.Y + $b.H / 2) 10; Nap 300; Shot 'pcp-drag'; Up; Nap 1200
      $after = PinNames
      $swapped = $after[0] -eq $pins[1] -and $after[1] -eq $pins[0]
      $a = NavItem $after[0]; $b = NavItem $after[1]
      MouseTo ($a.X + 20) ($a.Y + $a.H / 2); Nap 300; Down; Nap 120; DragGlide ($a.X + 20) ($a.Y + $a.H / 2) ($a.X + 20) ($b.Y + $b.H / 2) 10; Nap 300; Up; Nap 1200
      $back = ((PinNames) -join ',') -eq ($pins -join ',')
      Check ($swapped -and $back -and (Shown 'Date modified')) "a pinned folder dragged down past the next: $($after -join ', '); dragged back: $((PinNames) -join ', '); the list stays"
    } else { Say '  (fewer than two pinned folders: dragging not checked)' }
    # Properties of a file, inside the Launchpad: General, then Details; Esc closes it and the folder stays.
    RowProperties 'b-777'; Shot 'pcp-file'
    $general = (Shown 'Type of file') -and (Shown 'Size on disk') -and (Shown $pcDir) -and (Ours)
    ClickOn (Find 'Details' | Select-Object -First 1); Nap 1600; Shot 'pcp-details'
    # Windows' own words for the file's details ("Type", "File location", "Owner").
    $details = (Shown 'File location') -and (Shown 'Owner')
    Key 0x1B; Nap 700
    $closed = -not (Shown 'Size on disk') -and (Shown 'Date modified') -and (Ours)
    Check ($general -and $details -and $closed) "a file's Properties in the Launchpad: General ($general), Details ($details); Esc closes it, the folder stays ($closed)"
    # A folder's: what it holds, counted.
    RowProperties 'Many-777'; Nap 1500; Shot 'pcp-folder'
    $counted = Shown '1,000 files, 0 folders'
    Key 0x1B; Nap 600
    Check $counted "a folder's Properties count what it holds: 1,000 files, 0 folders"
    # A shortcut's opens on the Shortcut tab: its target as a box, where it starts.
    RowProperties 'run-777'; Shot 'pcp-shortcut'
    $shortcut = (Shown 'Target type') -and (Shown 'Start in') -and @(Find 'Target' | Where-Object Type -eq 'ControlType.Edit').Count -gt 0
    Key 0x1B; Nap 600
    Check $shortcut "a shortcut's Properties open on its Shortcut tab: Target, Start in"
    # Renamed from the panel's name box with Enter; Ctrl+Z: back.
    RowProperties 'file2-777'
    # A digit, which no input method composes (a letter waited in Microsoft Pinyin's candidates, and Enter only took it).
    $box = Find 'Name' | Where-Object Type -eq 'ControlType.Edit' | Select-Object -First 1
    if ($box) { ClickOn $box; Nap 300; Key 0x24; Nap 120; Key 0x31; Nap 300; Shot 'pcp-rename'; Key 0x0D; Nap 1800 }
    $renamed = Test-Path -LiteralPath (Join-Path $pcDir '1file2-777.txt')
    Chord @(0x11, 0x5A); Nap 1800
    $back = Test-Path -LiteralPath (Join-Path $pcDir 'file2-777.txt')
    Check ($renamed -and $back) "renamed from the panel's name box with Enter ($renamed); Ctrl+Z: back ($back)"
    # Alt+Enter with nothing picked: the folder's own, counted. Whatever is still open or picked is let go first.
    if (Shown 'Size on disk') { Key 0x1B; Nap 600 }
    if ((Status) -match 'selected') { Key 0x1B; Nap 400 }
    Chord @(0x12, 0x0D); Nap 2200; Shot 'pcp-own'
    $own = (Shown 'Contains') -and (Ours)
    Key 0x1B; Nap 600
    Check $own "Alt+Enter with nothing picked: the folder's own Properties"
    ClosePad
  }

  # A review's findings, 12 Dec 2026. Only the test folder's files change (a shortcut, an odd file, a folder and a ZIP are
  # made in it and taken away again), and the test copy's own pins; This PC's drives are only read. Enter is pressed only
  # on a path typed into the address bar.
  Part 'pcfixes' "PC folder fixes: Properties with a shortcut picked first, several drives' Properties, the keys in a right-click menu, Edit in Notepad dimmed where Windows has none, a path typed from the folder shown, a left-pane folder's ZIP beside it" {
    function NavItem([string]$name) { $h = Find 'Name' | Where-Object Type -eq 'ControlType.Text' | Select-Object -First 1; Find $name | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.X -lt $h.X - 10 } | Select-Object -First 1 }
    function InMenu { $fe = $UIA::FocusedElement; if (-not $fe) { return '' }; $c = $fe.Current; if ($c.ControlType -in [System.Windows.Automation.ControlType]::Button, [System.Windows.Automation.ControlType]::MenuItem) { $c.Name } else { '' } }
    $s = $ws.CreateShortcut((Join-Path $pcDir 'a-777.lnk')); $s.TargetPath = $env:ComSpec; $s.Save()
    Set-Content -LiteralPath (Join-Path $pcDir 'odd-777.xyzq') 'x'
    $rel = Join-Path $pcDir '7770'; New-Item -ItemType Directory -Force $rel | Out-Null
    try {
      OpenPad; GoPage ($pages - 1); Side
      # Run alone, this is the first open since starting: its tiles may take a moment longer to be there.
      $t = $null; for ($i = 0; $i -lt 4 -and -not $t; $i++) { try { $t = Tile 'pcfold-777' } catch { Nap 1200 } }
      if (-not $t) { throw "'pcfold-777' not found" }
      MouseTo $t.X $t.Y; Nap 450; Click; Nap 1500; Side
      # Several picked, the first a shortcut: the panel opens (it failed to, asking for a Shortcut tab that wasn't there).
      $r = PcRow 'a-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; HeldClick 0x11; Nap 400; RightClick; Nap 900
      ClickOn (Find 'Properties' | Select-Object -First 1); Nap 1500; Shot 'fix-props-two'
      $two = (Shown '2 files, 0 folders') -and (Shown 'Size on disk') -and (Ours)
      Key 0x1B; Nap 700
      Check $two "Properties of two items, a shortcut first: the panel opens (2 files, 0 folders)"
      # The keys in a right-click menu. The folder's own (nothing picked) leaves the keyboard in the search field, so Esc
      # reaches the Launchpad first: the arrows now take it into the menu (they moved what was behind it), and Esc
      # closes it. (A picked item's menu, in Windows 11's shape, takes the keyboard itself as it opens.)
      Key 0x1B; Nap 500
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; RightClick; Nap 900
      # UI Automation names the menu's first item as focused at once, though the keys still reach the Launchpad: what
      # shows it is that a second Down then moves through the menu itself.
      Key 0x28; Nap 500; $after = InMenu; Shot 'fix-menu-down'
      Key 0x28; Nap 500; $next = InMenu
      Key 0x1B; Nap 700
      $gone = @(Find 'Open in Explorer' | Where-Object Type -eq 'ControlType.MenuItem').Count -eq 0 -and (Shown 'Date modified') -and (Ours)
      Check ($after -ne '' -and $next -ne '' -and $next -ne $after -and $gone) "the folder's own menu: Down takes the keyboard into it (on '$after'), Down again moves on in it (to '$next'); Esc closes it, the folder stays ($gone)"
      # Opened with Shift+F10, as Explorer's: the keyboard is in it at once.
      Chord @(0x10, 0x79); Nap 1300; $keys = InMenu; Shot 'fix-menu-keys'
      Key 0x1B; Nap 700
      Check ($keys -ne '' -and @(Find 'Copy as path').Count -eq 0) "Shift+F10: the menu opens with the keyboard in it (on '$keys'), Esc closes it"
      # Edit in Notepad: dimmed once Windows' own menu is read, for a kind Windows offers it for not at all.
      $notepad = $null; $pdf = $null
      $r = PcRow 'odd-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 2800
      $e = Element 'Edit in Notepad'; if ($e) { $notepad = $e.Current.IsEnabled }; Shot 'fix-notepad-odd'
      Key 0x1B; Nap 700
      $r = PcRow 'b-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 2800
      $e = Element 'Edit in Notepad'; if ($e) { $pdf = $e.Current.IsEnabled }
      Key 0x1B; Nap 700
      if ($null -eq $notepad -and $null -eq $pdf) { Say '  (Edit in Notepad not offered here: Notepad from the Store is missing)' }
      else { Check ($notepad -eq $false -and $pdf -eq $true) "Edit in Notepad dimmed for an odd kind ($notepad), not for a PDF ($pdf)" }
      # Pinned to the left pane for the ZIP below, before leaving the folder.
      $r = PcRow 'Sub-777'; MouseTo $r.X $r.Y; Nap 300; Click; Nap 400; RightClick; Nap 900
      ClickOn (Find 'Pin to sidebar' | Select-Object -First 1); Nap 1500
      # A path of its own, typed (digits, which no input method composes): from the folder shown, not Launchpad's own.
      Chord @(0x11, 0x4C); Nap 600; Typed '7770'; Nap 300; Key 0x0D; Nap 1800; Shot 'fix-path'
      $there = (Shown '7770') -and (Shown 'This folder is empty.')
      Check $there "a path typed as '7770' opens the shown folder's 7770"
      # A left-pane folder's Compress to ZIP: beside it, not in the folder shown.
      $nav = NavItem 'Sub-777'; $zip = Join-Path $pcDir 'Sub-777.zip'; $made = $false; $notHere = $false
      if ($nav) {
        MouseTo ($nav.X + $nav.W / 2) ($nav.Y + $nav.H / 2); Nap 300; RightClick; Nap 1000
        ClickOn (Find 'Compress to ZIP file' | Select-Object -First 1); Nap 2500; Shot 'fix-zip'
        $made = Test-Path -LiteralPath $zip; $notHere = -not (Test-Path -LiteralPath (Join-Path $rel 'Sub-777.zip'))
        $nav = NavItem 'Sub-777'
        if ($nav) { MouseTo ($nav.X + $nav.W / 2) ($nav.Y + $nav.H / 2); Nap 300; RightClick; Nap 1000; ClickOn (Find 'Unpin from sidebar' | Select-Object -First 1); Nap 1200 }
      }
      Check ($made -and $notHere) "a left-pane folder's ZIP is made beside it ($made), not in the folder shown ($notHere)"
      # Several drives' Properties: their space together, never "Calculating" for ever.
      ClickOn (NavItem 'This PC'); Nap 1800
      Chord @(0x11, 0x41); Nap 500; Chord @(0x12, 0x0D); Nap 2500; Shot 'fix-drives'
      $drives = (Shown 'Capacity') -and (Shown 'Used space') -and -not (Shown 'Calculating…') -and -not (Shown 'Hidden')
      Key 0x1B; Nap 700
      Check $drives "This PC, every drive picked, Alt+Enter: their space together, nothing left calculating, no Hidden box"
      ClosePad
    }
    finally {
      Remove-Item -LiteralPath (Join-Path $pcDir 'a-777.lnk'), (Join-Path $pcDir 'odd-777.xyzq'), (Join-Path $pcDir 'Sub-777.zip') -Force -ErrorAction SilentlyContinue
      Remove-Item -LiteralPath $rel -Recurse -Force -ErrorAction SilentlyContinue
    }
  }

  Part 'close' 'Closing: a click on empty space, Alt+F4' {
    OpenPad; GoPage $pages; Empty; Click; Nap 1000
    Check (-not (Ours)) 'a click on empty space closes it'
    OpenPad; Guard
    if (-not (Ours)) { throw 'not in front' }
    [CK.M]::keybd_event(0x12, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30; [CK.M]::keybd_event(0x73, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30
    [CK.M]::keybd_event(0x73, 0, 2, [IntPtr]::Zero); [CK.M]::keybd_event(0x12, 0, 2, [IntPtr]::Zero); Nap 1200
    Check (-not (Ours) -and -not $script:proc.HasExited) 'Alt+F4 closes it, and Launchpad keeps running'
    OpenPad
    Check (Ours) 'and it opens again'
    ClosePad
  }

  # Earlier parts move and rename the test icons, so these work from the layout as it is, and only ever
  # open the third test icon ($last), whose name and place nothing else changes; Enter is pressed only once
  # it is shown. (On 4 Dec 2026 a check that pressed Enter on what it took for a test icon opened a real
  # app and a file instead.)
  Part 'keys' 'Keys: PageDown and PageUp' {
    $at = PageOf 'folder:1'; if ($at -lt 2) { throw "Smallfold isn't on a page after the first ($at)" }
    OpenPad
    Check (-not (Shown 'Smallfold')) 'the first page, without Smallfold'
    GoPage $at
    Check (Shown 'Smallfold') "PageDown to page $at, with Smallfold"
    Key 0x21; Nap 800
    Check (-not (Shown 'Smallfold')) 'PageUp back from it'
    ClosePad
  }

  Part 'local' 'Search of the Launchpad''s own items: arrows and Enter' {
    OpenPad; Key 0x39; Nap 80; Key 0x39; Nap 80; Key 0x39; Nap 1200; Shot 'local-search'
    $found = Shown $last
    Check $found "typing 999 finds '$last', inside a folder"
    if ($found) {
      # Right moves the choice on, Left back to the first result, which Enter opens.
      Key 0x27; Nap 200; Key 0x25; Nap 200
      $n = Launches; Key 0x0D; Nap 2600
      Check (((Launches) - $n) -eq 1 -and -not (Ours)) "Right, Left, Enter: it starts ($((Launches) - $n)) and the Launchpad closes"
    }
    else { Key 0x1B; Nap 400 }
    OpenPad
    Check ((TypingIn).Search -and -not (Shown 'This PC')) 'opened again, the search is empty'
    ClosePad
  }

  Part 'addagain' 'Add to Launchpad on an item already in a folder shows it there' {
    $lnk = Join-Path $Root "$last.lnk"
    OpenPad
    & $open --data $data --add $lnk; Nap 2500; Shot 'add-again'
    Check ((Find 'Bigfold' | Where-Object { $_.Type -eq 'ControlType.Text' -and $_.H -gt 30 * $scale }) -and (Shown $last)) "Bigfold opens, showing '$last'"
    Check (@((Layout).pages | ForEach-Object { $_ }) -notcontains "path:$lnk") 'and it is not added a second time'
    ClosePad
  }

  # Without the cover for a moment: a full-screen window, it makes Windows tuck the taskbar away, which
  # hid the problem. Nothing is clicked; keys go only to the test copy.
  Part 'ontop' 'Over the taskbar, even after Windows took it off the always-on-top layer' {
    if (-not ('CKT.U' -as [type])) {
      Add-Type -Name U -Namespace CKT -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr w, System.IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string name);
[DllImport("user32.dll")] public static extern System.IntPtr GetWindow(System.IntPtr w, uint cmd);
[DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr w, int i);
'@
    }
    $lpw = [CK.M]::Find([uint32]$script:proc.Id, 'WinUIDesktopWin32WindowClass'); $tray = [CKT.U]::FindWindow('Shell_TrayWnd', $null)
    function OnTop { ([CKT.U]::GetWindowLong($lpw, -20) -band 8) -ne 0 }
    function TrayAbove { $w = $lpw; for ($i = 0; $i -lt 300; $i++) { $w = [CKT.U]::GetWindow($w, 3); if ($w -eq [IntPtr]::Zero) { return $false }; if ($w -eq $tray) { return $true } }; $false }
    $shield.Hide(); Nap 300
    try {
      # Off the layer from outside, as Windows did to Gu's copy after waking (4 Dec 2026).
      [void][CKT.U]::SetWindowPos($lpw, [IntPtr](-2), 0, 0, 0, 0, 0x13)
      OpenPad; Nap 1000
      Check ((OnTop) -and -not (TrayAbove)) "opened: on top again, the taskbar under it"
      # While open: off the layer again, and the taskbar raised over it.
      [void][CKT.U]::SetWindowPos($lpw, [IntPtr](-2), 0, 0, 0, 0, 0x13); [void][CKT.U]::SetWindowPos($tray, [IntPtr](-1), 0, 0, 0, 0, 0x13)
      Nap 100; $was = TrayAbove; Nap 1200
      Check ($was -and (OnTop) -and -not (TrayAbove)) "the taskbar raised over it ($was) goes back under it within a second"
      ClosePad
    }
    finally { $shield.Show(); $shield.Activate(); Nap 500 }
  }

  Part 'editor' 'The icon editor: a size kept with Done, Reset taken back' {
    OpenPad; GoPage 2; Side
    $name = (AppNames)[0]; if (-not $name) { throw 'no app on the page' }
    # Each icon's look as the copied layout has it: the app may already have one of Gu's changes (Voice access did on
    # 7 Dec 2026, and the check had taken any app with a look to be one it hadn't changed).
    $had = @{}; (Layout).custom.PSObject.Properties | Where-Object { $_.Value.look } | ForEach-Object { $had[$_.Name] = ($_.Value.look | ConvertTo-Json -Compress) }
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Edit icon'; Nap 1200; Shot 'editor'
    # The name field focused, then its last four letters selected (Shift+Left): pictures to compare where the letters are and that the selection shows.
    $field = Element 'Name' ([System.Windows.Automation.ControlType]::Edit)
    if ($field) {
      $field.SetFocus(); Nap 400; Key 0x23; Nap 200; Shot 'editor-name-focused'
      Guard; if (-not (Ours)) { throw "the test copy isn't in front: no key sent" }
      [CK.M]::keybd_event(0xA0, 0x2A, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40
      try { foreach ($i in 1..4) { Key 0x25; Nap 60 } } finally { Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0xA0, 0x2A, 2, [IntPtr]::Zero) }
      Nap 300; Shot 'editor-name-selected'
    }
    Check ($null -ne $field) 'the editor has its Name field'
    $size = Element 'Size' ([System.Windows.Automation.ControlType]::Slider)
    if (-not $size) { throw 'no Size slider' }
    $size.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(120); Nap 500
    $done = Find 'Done' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1; ClickOn $done; Nap 1200
    $new = @((Layout).custom.PSObject.Properties | Where-Object { $_.Value.look -and ($_.Value.look | ConvertTo-Json -Compress) -ne $had[$_.Name] })
    Check ($new.Count -eq 1 -and [Math]::Abs($new[0].Value.look.scale - 1.2) -lt 0.001) "Done keeps '$name' at 120% ($($new.Count) changed)"
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Edit icon'; Nap 1200
    $reset = Find 'Reset' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1; ClickOn $reset; Nap 500
    Key 0x1B; Nap 1200
    Check ($new.Count -eq 1 -and -not (Layout).custom.($new[0].Name).look) 'Reset, then Esc: drawn as Launchpad draws it'
    ClosePad
  }

  Part 'admin' 'Run as admin: offered for a Store app Windows can run so (as Terminal), not for one it cannot (as Calculator); never pressed, as it asks Windows for rights' {
    # Store apps as the test copy read them, whether Windows offers to run each as administrator; then one of each kind on a page
    # (the test layout puts the first 83 items in its two folders, so which apps are on pages depends on the layout).
    $read = Get-Content (Join-Path $data 'apps.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $store = @{}; foreach ($a in $read.apps) { if ($a.parsing.Contains('!') -and -not $a.parsing.Contains('\') -and $null -ne $a.admin) { $store[$a.name] = [bool]$a.admin } }
    Check ($store.Count -gt 0 -and @($store.Values | Where-Object { $_ }).Count -gt 0 -and @($store.Values | Where-Object { -not $_ }).Count -gt 0) ("the test copy read {0} Store apps, {1} that can run as admin" -f $store.Count, @($store.Values | Where-Object { $_ }).Count)
    $pick = @{}
    OpenPad
    for ($p = 1; $p -le 6 -and $pick.Count -lt 2; $p++) {
      foreach ($n in AppNames) { if ($store.ContainsKey($n) -and -not $pick.ContainsKey($store[$n])) { $pick[$store[$n]] = [pscustomobject]@{ Name = $n; Page = $p } } }
      Key 0x22; Nap 650
    }
    ClosePad
    foreach ($can in $true, $false) {
      $w = $pick[$can]
      if (-not $w) { Check $false "a Store app that $(if ($can) { 'can' } else { 'cannot' }) run as admin, on a page"; continue }
      OpenPad; GoPage $w.Page
      $t = Tile $w.Name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800
      $offered = @(Find 'Run as admin' | Where-Object Type -eq 'ControlType.MenuItem').Count -gt 0
      Check ($offered -eq $can) ("{0}'s menu {1} Run as admin (Windows {2})" -f $w.Name, $(if ($offered) { 'offers' } else { 'has no' }), $(if ($can) { 'offers it' } else { "doesn't" }))
      Key 0x1B; Nap 500
      ClosePad
    }
  }

  Part 'addfile' "Add file, Add folder and the icon editor's Change: Windows' dialogs in the middle of the screen, not its corner" {
    # The dialog the test copy shows now: in the middle, then closed by the script itself, as Cancel would (nothing is added or changed).
    function DialogInMiddle([string]$what, [string]$shot) {
      $dlg = [CK.M]::Find([uint32]$script:proc.Id, '#32770')
      if ($dlg -eq [IntPtr]::Zero) {
        # WinUI's pickers show Windows' dialog from a process of their own, PickerHost: the one in front, just opened by the test copy.
        $fw = [CK.M]::GetForegroundWindow(); $front = $UIA::FromHandle($fw).Current
        $who = (Get-Process -Id $front.ProcessId).ProcessName
        if ($front.ClassName -eq '#32770' -and $who -eq 'PickerHost') { $dlg = $fw }
        else { Check $false "$what opens a dialog (in front: $who [$($front.ClassName)] '$($front.Name)')"; return }
      }
      Shot $shot
      $r = New-Object CK.M+RECT; [void][CK.M]::GetWindowRect($dlg, [ref]$r)
      $cx = ($r.L + $r.R) / 2; $cy = ($r.T + $r.B) / 2
      Check ([Math]::Abs($cx - $sw / 2) -lt $sw * 0.1 -and [Math]::Abs($cy - $sh / 2) -lt $sh * 0.15) "$what's dialog in the middle ($($r.L),$($r.T) to $($r.R),$($r.B))"
      [void][CK.M]::PostMessage($dlg, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero); Nap 1200
      $gone = New-Object CK.M+RECT
      Check (-not [CK.M]::GetWindowRect($dlg, [ref]$gone) -and -not [CK.M]::Shown([uint32]$script:proc.Id, '#32770') -and (Ours)) "closed again, and the Launchpad has the keyboard"
    }
    OpenPad; Empty; RightClick; Nap 800; MenuClick 'Add file'; Nap 2000
    DialogInMiddle 'Add file' 'addfile'
    Empty; RightClick; Nap 800; MenuClick 'Add folder'; Nap 2000
    DialogInMiddle 'Add folder' 'addfolder'
    GoPage 2; Side
    $name = (AppNames)[0]; if (-not $name) { throw 'no app on the page' }
    $t = Tile $name; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Edit icon'; Nap 1200
    $change = Find 'Change' | Where-Object Type -eq 'ControlType.Button' | Select-Object -First 1
    if (-not $change) { throw 'no Change button in the icon editor' }
    ClickOn $change; Nap 2000
    DialogInMiddle "The icon editor's Change" 'editor-change'
    # Nothing changed: Esc leaves the icon as it was.
    Key 0x1B; Nap 1000
    ClosePad
  }

  Part 'settings' 'Settings: every page opens, and the grid is changed from there' {
    OpenPad; GoPage $pages; Empty; RightClick; Nap 800; MenuClick 'Settings'; Nap 3000
    $mine = New-Object System.Windows.Automation.PropertyCondition ($UIA::ProcessIdProperty), $script:proc.Id
    $win = @($UIA::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $mine) | Where-Object { $_.Current.Name -like '*Settings*' })[0]
    Check ([bool]$win) 'Settings opens from the empty-space menu'
    if (-not $win) { return }
    $found = $null
    foreach ($page in 'General', 'Appearance', 'Search', 'Hidden items', 'Storage') {
      $item = Element $page ([System.Windows.Automation.ControlType]::ListItem)
      if (-not $item) { Check $false "$page in the list"; continue }
      $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Nap 1000; Shot "settings-$page"
      # Its title, right of the list of pages.
      $right = $item.Current.BoundingRectangle.Right
      $title = @($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), $page)) | Where-Object { $_.Current.BoundingRectangle.X -gt $right })
      Check ($title.Count -ge 1) "$page opens"
      if (-not $found -and (Element 'Roomy' ([System.Windows.Automation.ControlType]::Button))) { $found = $page }
    }
    Check ([bool]$found) "the grid's choice is on $found"
    if ($found) {
      (Element $found ([System.Windows.Automation.ControlType]::ListItem)).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Nap 1000
      # Every item kept, on pages of at most 24. Not "more pages": Gu's 72 items of 8 Dec 2026 fill three Roomy pages exactly.
      $items = @((Layout).pages | ForEach-Object { @($_) }).Count
      (Element 'Roomy' ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Nap 1500
      $roomy = Layout
      $kept = @($roomy.pages | ForEach-Object { @($_) }).Count
      Check ($roomy.grid -eq 'roomy' -and $kept -eq $items -and @($roomy.pages).Count -ge [Math]::Ceiling($items / 24) -and -not (@($roomy.pages) | Where-Object { @($_).Count -gt 24 })) "Roomy: all $kept items ($items before) on $(@($roomy.pages).Count) pages of at most 24"
      (Element 'Dense' ([System.Windows.Automation.ControlType]::Button)).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Nap 1500
      Check ((Layout).grid -eq 'dense') 'and back to Dense'
    }
    $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Nap 1500
    Check (-not $script:proc.HasExited) 'Settings closes; Launchpad keeps running'
  }

  Part 'bar' 'The search bar: Left Alt twice, typing, Enter, Ctrl+Enter, the web search, Esc, Alt+F4, over the Launchpad' {
    # Left Alt tapped twice; sent only while this script's shield or the test copy is in front.
    function InFront { $p = [uint32]0; [void][CK.M]::GetWindowThreadProcessId([CK.M]::GetForegroundWindow(), [ref]$p); [pscustomobject]@{ Shield = $p -eq $PID; Ours = $p -eq $script:proc.Id } }
    function AltTwice {
      Guard; $f = InFront; if (-not ($f.Shield -or $f.Ours)) { throw 'neither the shield nor the test copy is in front: no key sent' }
      foreach ($i in 1, 2) { [CK.M]::keybd_event(0xA4, 0x38, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 50; [CK.M]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero); Start-Sleep -Milliseconds 120 }
    }
    # Left Alt held twice for something done with the mouse: a click, or the wheel. Only on the shield, at the margin.
    function AltWith([scriptblock]$mouse) {
      MouseTo ($sw * 0.03) ($sh * 0.5)
      Guard; if (-not (InFront).Shield) { throw 'the shield is not in front: no key sent' }
      foreach ($i in 1, 2) { [CK.M]::keybd_event(0xA4, 0x38, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; & $mouse; Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero); Start-Sleep -Milliseconds 120 }
    }
    function BarIn { (Ours) -and $UIA::FromHandle([CK.M]::GetForegroundWindow()).Current.Name -eq 'Launchpad search' }
    function WaitBar([bool]$in, [int]$ms = 1500) { $t = [Diagnostics.Stopwatch]::StartNew(); while ((BarIn) -ne $in -and $t.ElapsedMilliseconds -lt $ms) { Start-Sleep -Milliseconds 10 }; $t.ElapsedMilliseconds }
    # The bar's rows, top first, with whether each is the chosen one.
    function Rows {
      $w = $UIA::FromHandle([CK.M]::GetForegroundWindow())
      $cond = New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)
      @($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) | ForEach-Object { [pscustomobject]@{ Name = $_.Current.Name; Help = $_.Current.HelpText; Chosen = $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected; Y = $_.Current.BoundingRectangle.Y } } | Sort-Object Y)
    }
    # The 999 item: the parts before rename the 777 one.
    function Type999 { foreach ($i in 1..3) { Key 0x39; Nap 80 }; Nap 900 }
    # Enter only on the test item, found by its name and chosen.
    function EnterOnTest { $c = @(Rows | Where-Object Chosen); if (-not ($c.Count -eq 1 -and $c[0].Name -eq $last)) { throw "the chosen row isn't '$last': Enter not pressed" }; Key 0x0D }
    # Ctrl+Enter, the same way: only on the test item.
    function CtrlEnterOnTest {
      $c = @(Rows | Where-Object Chosen); if (-not ($c.Count -eq 1 -and $c[0].Name -eq $last)) { throw "the chosen row isn't '$last': Ctrl+Enter not pressed" }
      Guard; if (-not (Ours)) { throw "the test copy isn't in front: no key sent" }
      [CK.M]::keybd_event(0xA2, 0x1D, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40
      try { Key 0x0D } finally { Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0xA2, 0x1D, 2, [IntPtr]::Zero) }
    }
    # File Explorer's windows showing the test items' folder.
    function ExplorerAtRoot { @((New-Object -ComObject Shell.Application).Windows() | Where-Object { try { $_.Document.Folder.Self.Path -eq $Root } catch { $false } }) }
    $full = $shield.Bounds
    try {
      $shield.Activate(); Nap 400
      AltTwice; Nap 900
      Check (-not (BarIn)) 'not over a full-screen window (the shield)'
      # The shield a few pixels short of the screen: no longer full-screen.
      $shield.Bounds = New-Object System.Drawing.Rectangle 0, 0, $sw, ($sh - 6); $shield.Activate(); Nap 500
      # The shield is the script's own window: a click on it does nothing.
      AltWith { Click }; Nap 900
      Check (-not (BarIn) -and (InFront).Shield) 'Left Alt held for a click, twice, does not open it (as Ctrl+click picks files)'
      AltWith { Wheel -120 }; Nap 900
      Check (-not (BarIn) -and (InFront).Shield) 'nor held for the wheel, twice'
      AltTwice; $ms = WaitBar $true; Nap 400; Shot 'bar-open'
      $box = $UIA::FromHandle([CK.M]::GetForegroundWindow()).Current.BoundingRectangle
      Check ((BarIn) -and (TypingIn)) "Left Alt twice opens it in front, typing into its field ($ms ms after the second Alt)"
      # Windows counts a border of its own around it, about 12 px, unseen.
      Check ([Math]::Abs($box.X + $box.Width / 2 - $sw / 2) -le 4 -and $box.Y -gt $sh * 0.12 -and $box.Y -lt $sh * 0.25 -and $box.Width - 600 * $scale -ge 0 -and $box.Width - 600 * $scale -le 30) ("in the upper middle, 600 wide: {0:N0},{1:N0} {2:N0}x{3:N0}" -f $box.X, $box.Y, $box.Width, $box.Height)
      Type999; Shot 'bar-999'
      $rows = Rows
      Check ($rows.Count -ge 2 -and $rows[0].Name -like '*: 999' -and -not $rows[0].Chosen -and $rows[1].Name -eq $last -and $rows[1].Chosen) "typing 999 lists a web search on top, not chosen, then '$last', chosen ($(($rows | ForEach-Object Name) -join ', '))"
      $grown = $UIA::FromHandle([CK.M]::GetForegroundWindow()).Current.BoundingRectangle
      # The web search's row and up to six results in view (8 Dec 2026); more scroll.
      $inView = [Math]::Min($rows.Count, 7)
      Check ([Math]::Abs($grown.Height - $box.Height - (1 + 4 + 44 * $inView) * $scale) -le 3 -and $grown.Y -eq $box.Y) ("grown down by its rows: {0:N0} more for {1} in view" -f ($grown.Height - $box.Height), $inView)
      Key 0x1B; Nap 400
      Check ((BarIn) -and (Rows).Count -eq 0) 'Esc clears the field first'
      # A Windows Settings page by its pinyin: looked for by name, never opened.
      foreach ($k in 0x4C, 0x41, 0x4E, 0x59, 0x41) { Key ([byte]$k); Nap 80 }; Nap 900; Shot 'bar-settings'
      $rows = Rows
      Check (@($rows | Where-Object { $_.Name -in 'Devices', '设备' }).Count -eq 1) "typing lanya lists Settings' Bluetooth & devices page ($(($rows | ForEach-Object Name) -join ', '))"
      Key 0x1B; Nap 400
      # A slip (5 Dec 2026): 999nopo, two letters swapped and the dash left out, still finds the test item, chosen.
      foreach ($k in 0x39, 0x39, 0x39, 0x4E, 0x4F, 0x50, 0x4F) { Key ([byte]$k); Nap 80 }; Nap 900; Shot 'bar-slip'
      $rows = Rows
      Check ($rows.Count -ge 2 -and $rows[1].Name -eq $last -and $rows[1].Chosen) "typing 999nopo, a slip, still finds '$last', chosen ($(($rows | ForEach-Object Name) -join ', '))"
      # With Microsoft Pinyin in Chinese mode, Esc first drops only the letters being composed and leaves 999.
      Key 0x1B; Nap 400
      if ((Rows).Count -gt 0) { Key 0x1B; Nap 400 }
      Key 0x1B; Nap 600
      Check (-not (Ours) -and (InFront).Shield) 'a second Esc closes it, and the keyboard goes back to the window before'
      AltTwice; [void](WaitBar $true); Type999
      $n = Launches; EnterOnTest; Nap 2600
      Check (((Launches) - $n) -eq 1 -and -not (BarIn)) "Enter opens the chosen row ($((Launches) - $n)) and closes it"
      # Ctrl+Enter: File Explorer at the test item's folder with it selected; only a window it opened is closed.
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Type999
      $before = @(ExplorerAtRoot | ForEach-Object HWND); $n = Launches; CtrlEnterOnTest
      $t = [Diagnostics.Stopwatch]::StartNew(); $new = @()
      while ($new.Count -eq 0 -and $t.ElapsedMilliseconds -lt 6000) { Start-Sleep -Milliseconds 200; $new = @(ExplorerAtRoot | Where-Object { $_.HWND -notin $before }) }
      Nap 800; Shot 'bar-ctrl-enter'
      $picked = @($new | ForEach-Object { @($_.Document.SelectedItems()) | ForEach-Object Path })
      Check ($new.Count -eq 1 -and $picked -contains (Join-Path $Root "$last.lnk") -and ((Launches) - $n) -eq 0 -and -not (BarIn)) "Ctrl+Enter shows the chosen row in File Explorer, selected ($($picked -join ', ')), opens nothing and closes the bar"
      foreach ($w in $new) { $w.Quit() }
      Nap 600
      # The web search on top: Up chooses it, and Enter searches only when it uses the test's stand-in for Chrome.
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Type999
      Key 0x26; Nap 300
      $r = @(Rows)
      Check ($r.Count -ge 2 -and $r[0].Chosen -and $r[0].Name -like '*: 999') "Up chooses the web search ($($r[0].Name))"
      Key 0x28; Nap 300
      Check (@(Rows)[1].Chosen) 'Down goes back to the first result'
      Key 0x26; Nap 300
      $r = @(Rows); if (-not ($r[0].Chosen -and $r[0].Help -eq $chromeStandIn)) { throw "the web search doesn't use the test's stand-in for Chrome ('$($r[0].Help)'): Enter not pressed" }
      $had = if (Test-Path $chromeLog) { @(Get-Content $chromeLog).Count } else { 0 }
      Key 0x0D
      $t = [Diagnostics.Stopwatch]::StartNew()
      while (-not ((Test-Path $chromeLog) -and @(Get-Content $chromeLog).Count -gt $had) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
      $line = if (Test-Path $chromeLog) { @(Get-Content $chromeLog)[-1] } else { '' }
      Check ($line -match 'https://www\.google\.com/search\?q=999' -and -not (BarIn)) "Enter on it gives Chrome a Google search for 999 ($line) and closes the bar"
      # Shift+Enter searches at once, with the first result still chosen; again only through the stand-in.
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Type999
      $r = @(Rows); if (-not ($r.Count -ge 2 -and $r[0].Help -eq $chromeStandIn -and $r[1].Chosen)) { throw "the web search doesn't use the test's stand-in for Chrome ('$($r[0].Help)'), or the first result isn't chosen: Shift+Enter not pressed" }
      $had = @(Get-Content $chromeLog).Count; $n = Launches
      Guard; if (-not (Ours)) { throw "the test copy isn't in front: no key sent" }
      [CK.M]::keybd_event(0xA0, 0x2A, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40
      try { Key 0x0D } finally { Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0xA0, 0x2A, 2, [IntPtr]::Zero) }
      $t = [Diagnostics.Stopwatch]::StartNew()
      while (@(Get-Content $chromeLog).Count -le $had -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
      Nap 500
      $line = @(Get-Content $chromeLog)[-1]
      Check (@(Get-Content $chromeLog).Count -eq $had + 1 -and $line -match 'https://www\.google\.com/search\?q=999' -and ((Launches) - $n) -eq 0 -and -not (BarIn)) "Shift+Enter searches Chrome for 999 at once ($line), opens nothing else and closes the bar"
      # Nothing else found: the web search is chosen, so Enter searches. Put in through UI Automation, not typed, so no input method.
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true)
      $edit = $UIA::FromHandle([CK.M]::GetForegroundWindow()).FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Edit)))
      $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('zqxjkwvqz'); Nap 1200
      $r = @(Rows)
      Check ($r.Count -eq 1 -and $r[0].Chosen) "with nothing else found, the web search is the one row and chosen ($(($r | ForEach-Object Name) -join ', '))"
      # More than six results (8 Dec 2026): seven rows in view, the rest reached by Down and PageUp, the chosen one always in view.
      $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('se'); Nap 1200
      $bar = $UIA::FromHandle([CK.M]::GetForegroundWindow()).Current.BoundingRectangle
      $r = @(Rows)
      Check ($r.Count -ge 10 -and [Math]::Abs($bar.Height - $box.Height - (1 + 4 + 44 * 7) * $scale) -le 3) ("se: {0} rows, the bar {1:N0} taller for seven in view" -f $r.Count, ($bar.Height - $box.Height))
      foreach ($i in 1..8) { Key 0x28; Nap 60 }
      Nap 300; Shot 'bar-scrolled'
      $chosen = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem))) | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected })
      $c = if ($chosen.Count -eq 1) { $chosen[0].Current.BoundingRectangle } else { $null }
      Check ($c -and $c.Y -ge $bar.Y -and $c.Y + $c.Height -le $bar.Y + $bar.Height + 2) ("Down eight times scrolls the ninth result into view: {0:N0} to {1:N0} inside {2:N0} to {3:N0}" -f $c.Y, ($c.Y + $c.Height), $bar.Y, ($bar.Y + $bar.Height))
      Key 0x21; Nap 300
      # In the bar's own order (rows scrolled out of view sit above it on screen, so not by height).
      $r = @($UIA::FromHandle([CK.M]::GetForegroundWindow()).FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem))) | ForEach-Object { [pscustomobject]@{ Name = $_.Current.Name; Chosen = $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } })
      Check ($r.Count -gt 4 -and $r[3].Chosen) "PageUp goes back six, to the third result ($(($r | Where-Object Chosen).Name), row $([array]::IndexOf(@($r | ForEach-Object Chosen), $true)))"
      Key 0x1B; Nap 300; Key 0x1B; Nap 500
      # Websites (8 Dec 2026), from the stand-in Chrome profile: a guess in grey, Tab fills it in and Enter opens it; a typed
      # address opens directly; a file's name stays a search. Enter only on a row that opens through the stand-in Chrome.
      function BarEdit { $UIA::FromHandle([CK.M]::GetForegroundWindow()).FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Edit))) }
      function SetTyped([string]$text) { (BarEdit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text) }
      function Typed { (BarEdit).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
      function Grey { [bool]$UIA::FromHandle([CK.M]::GetForegroundWindow()).FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), 'est.com')) }
      function EnterOnSite([string]$text) {
        $r = @(Rows); if (-not ($r.Count -ge 1 -and $r[0].Chosen -and $r[0].Help -eq $chromeStandIn -and $r[0].Name -match "^(Open in Chrome|在 Chrome 中打开): $([regex]::Escape($text))$")) { throw "the chosen row doesn't open $text through the test's stand-in for Chrome ('$($r[0].Name)', '$($r[0].Help)'): Enter not pressed" }
        $had = if (Test-Path $chromeLog) { @(Get-Content $chromeLog).Count } else { 0 }
        Key 0x0D
        $t = [Diagnostics.Stopwatch]::StartNew()
        while (-not ((Test-Path $chromeLog) -and @(Get-Content $chromeLog).Count -gt $had) -and $t.ElapsedMilliseconds -lt 5000) { Start-Sleep -Milliseconds 100 }
        if ((Test-Path $chromeLog) -and @(Get-Content $chromeLog).Count -gt $had) { @(Get-Content $chromeLog)[-1].Trim(' ', '"') } else { '' }
      }
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Nap 300
      SetTyped 'zqxt'; Nap 300; Key 0x23; Nap 900; Shot 'bar-guess'
      $r = @(Rows)
      Check ((Grey) -and $r.Count -ge 1 -and $r[0].Name -match ': zqxt$') "typing zqxt shows the rest of zqxtest.com in grey, the top row still the web search ($($r[0].Name))"
      Key 0x09; Nap 900; Shot 'bar-tab'
      $r = @(Rows)
      Check ((Typed) -eq 'zqxtest.com' -and -not (Grey) -and $r.Count -ge 1 -and $r[0].Chosen -and $r[0].Name -match '^(Open in Chrome|在 Chrome 中打开): zqxtest\.com$') "Tab fills in zqxtest.com, and the row that opens it is chosen ($($r[0].Name))"
      $line = EnterOnSite 'zqxtest.com'
      Check ($line -eq 'https://zqxtest.com' -and -not (BarIn)) "Enter opens it in Chrome ($line) and closes the bar"
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Nap 300
      SetTyped 'zqxsite.org/a'; Nap 1200; Shot 'bar-address'
      $line = EnterOnSite 'zqxsite.org/a'
      Check ($line -eq 'https://zqxsite.org/a' -and -not (BarIn)) "a typed address's row is chosen, and Enter opens it ($line)"
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Nap 300
      SetTyped 'readme.md'; Nap 1200
      $r = @(Rows)
      Check ($r.Count -ge 1 -and $r[0].Name -match '^(Search in Chrome|在 Chrome 中搜索): readme\.md$') "readme.md stays a search, not an address ($($r[0].Name))"
      Key 0x1B; Nap 300; Key 0x1B; Nap 500
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Nap 300; AltTwice; Nap 600
      Check (-not (Ours) -and (InFront).Shield) 'Left Alt twice again closes it'
      # A close request (Alt+F4) only closes it, as Esc does: its window stays for the next time (7 Dec 2026). Alt+F4 only while the bar is in front.
      $shield.Activate(); Nap 400
      AltTwice; [void](WaitBar $true); Nap 300
      Guard; if (-not (BarIn)) { throw "the bar isn't in front: Alt+F4 not pressed" }
      [CK.M]::keybd_event(0xA4, 0x38, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40
      try { [CK.M]::keybd_event(0x73, 0x3E, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30; [CK.M]::keybd_event(0x73, 0x3E, 2, [IntPtr]::Zero) } finally { Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero) }
      Nap 700
      $gone = -not (BarIn)
      $shield.Activate(); Nap 400
      AltTwice; $ms = WaitBar $true
      Check ($gone -and (BarIn) -and -not $script:proc.HasExited) "Alt+F4 closes it, and Left Alt twice opens it again ($ms ms)"
      if (BarIn) { Key 0x1B; Nap 500 }
      OpenPad; AltTwice; $ms = WaitBar $true; Nap 300; Shot 'bar-over-launchpad'
      Check (BarIn) "over the Launchpad: the Launchpad closes and the bar opens ($ms ms)"
      Key 0x1B; Nap 600
      Check (-not (Ours) -and (InFront).Shield) 'Esc gives the keyboard back to the window before the Launchpad'
    }
    finally { $shield.Bounds = $full; $shield.Activate(); Nap 300 }
  }

  # Every file the test copy has loaded by now, every screen having been shown, so the ones never loaded can be left
  # out of publishing (7 Dec 2026). In $Root\modules.txt.
  try { $script:proc.Refresh(); $script:proc.Modules | ForEach-Object FileName | Sort-Object | Set-Content (Join-Path $Root 'modules.txt') } catch { Say "  modules: $($_.Exception.Message)" }
  # Gu, 11 Dec 2026: "sometimes double click ctrl may stuck and can't open the search box" (Windows refused the
  # bar the front three times in a row). Over Start, which stays above every app, the bar closes it first.
  Part 'barstart' "The search bar over Windows' Start menu: Start closes, the bar comes forward and takes the typing" {
    function StartIn { $p = [uint32]0; [void][CK.M]::GetWindowThreadProcessId([CK.M]::GetForegroundWindow(), [ref]$p); (Get-Process -Id $p -ErrorAction SilentlyContinue).ProcessName -in 'StartMenuExperienceHost', 'SearchHost' }
    function BarIn { (Ours) -and $UIA::FromHandle([CK.M]::GetForegroundWindow()).Current.Name -eq 'Launchpad search' }
    $full = $shield.Bounds
    try {
      # A few pixels short of the screen, so the shield isn't a full-screen window the bar stays away from.
      $shield.Bounds = New-Object System.Drawing.Rectangle 0, 0, $sw, ($sh - 6); $shield.Activate()
      function ShieldIn { $p = [uint32]0; [void][CK.M]::GetWindowThreadProcessId([CK.M]::GetForegroundWindow(), [ref]$p); $p -eq $PID }
      $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (ShieldIn) -and $t.ElapsedMilliseconds -lt 2000) { Nap 100; $shield.Activate() }
      Nap 300
      Guard; if (-not (ShieldIn)) { throw "the shield isn't in front: the Windows key not sent ($(Front))" }
      [CK.M]::keybd_event(0x5B, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [CK.M]::keybd_event(0x5B, 0, 2, [IntPtr]::Zero)
      $t = [Diagnostics.Stopwatch]::StartNew(); while (-not (StartIn) -and $t.ElapsedMilliseconds -lt 2500) { Nap 50 }
      $start = StartIn; Nap 400; Shot 'barstart-start'
      # Left Alt twice, only while Start is what is in front.
      Guard; if (-not (StartIn)) { throw "Start isn't in front: Left Alt not sent ($(Front))" }
      foreach ($i in 1, 2) { [CK.M]::keybd_event(0xA4, 0x38, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 50; [CK.M]::keybd_event(0xA4, 0x38, 2, [IntPtr]::Zero); Start-Sleep -Milliseconds 120 }
      $t.Restart(); while (-not (BarIn) -and $t.ElapsedMilliseconds -lt 2000) { Nap 20 }
      $ms = $t.ElapsedMilliseconds; $in = BarIn; $typing = TypingIn; Shot 'barstart-bar'
      Check ($start -and $in -and $typing.Seen -and -not (StartIn)) "Start open ($start), Left Alt twice: Start closes and the bar is in front ($in, $ms ms), typing into its field"
      if (BarIn) { Key 0x1B; Nap 600 }
      Check (-not (Ours) -and -not (StartIn)) "Esc closes the bar; Start stays closed"
    }
    finally {
      # Start left open by a failure is closed as by hand.
      if (StartIn) { [CK.M]::keybd_event(0x1B, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 30; [CK.M]::keybd_event(0x1B, 0, 2, [IntPtr]::Zero); Nap 600 }
      $shield.Bounds = $full; $shield.Activate(); Nap 300
    }
  }

  if (Wanted 'quit') {
    Say 'Quit while a name is being changed'
    # Its page from the layout: the parts before may have moved it.
    OpenPad; GoPage (@((Layout).pages | ForEach-Object { @($_).Contains('folder:1') }).IndexOf($true) + 1)
    $t = Tile 'Smallfold'; MouseTo $t.X $t.Y; Nap 450; RightClick; Nap 800; MenuClick 'Rename'; Nap 700
    if ((TypingIn).Search) { throw 'no name box' }
    Key 0x37; Nap 300
    & $open --data $data --quit; Nap 3000
    Check ($script:proc.HasExited -and $script:proc.ExitCode -eq 0 -and -not (Test-Path (Join-Path $data 'error.log'))) "it quit (code $($script:proc.ExitCode)), with nothing logged"
    Check ((Layout).folders.'folder:1'.name -eq '7') "the name typed is kept ('$((Layout).folders.'folder:1'.name)')"
  }
}
catch { $script:failed++; Say "STOPPED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))" }
finally {
  try { & $open --data $data --quit } catch { }
  Start-Sleep 3
  $shield.Close(); $shield.Dispose()
  [void][CK.M]::SetCursorPos($p0.X, $p0.Y)
  $err = Join-Path $data 'error.log'
  if (Test-Path $err) { Say '  the test copy''s error.log:'; Get-Content $err | Select-String -NotMatch '^\s+at ' | ForEach-Object { Say "    $_" } } else { Say '  the test copy logged nothing' }
  Say "  test copy still running: $([bool]($script:proc -and -not $script:proc.HasExited)); failed: $($script:failed)"
  # The PC folder's test files go; their folder too, when it holds nothing else.
  Remove-Item -LiteralPath $pcDir -Recurse -Force -ErrorAction SilentlyContinue
  if ($PcRoot -ne $Root -and (Test-Path $PcRoot) -and -not (Get-ChildItem -LiteralPath $PcRoot -Force)) { Remove-Item -LiteralPath $PcRoot -Force }
}
