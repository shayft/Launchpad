param([Parameter(Mandatory)][string]$Published, [string]$Root = (Join-Path $env:TEMP 'launchpad-setup'))
# A first start and Settings → Remove from this PC, in test copies with data folders of their own under
# %TEMP% (so Windows' Start menu, Explorer menu and startup list are left alone), through UI Automation:
# no mouse or keys are sent, but Settings and its dialog show on screen, so run it through waitidle.ps1.
# Pictures in $Root\shots. Two test folders end up in the Recycle Bin. (2 Dec 2026)
#   pwsh -NoProfile -Command "& tools\frames\waitidle.ps1 -Test '<full path>\setup.ps1' -Parameters @{ Published = '<folder>' }"
$ErrorActionPreference = 'Stop'
$pub = (Resolve-Path $Published).Path
$exe = Join-Path $pub 'Launchpad.exe'; $open = Join-Path $pub 'LaunchpadOpen.exe'
$shots = Join-Path $Root 'shots'
Add-Type -Name M -Namespace SU -MemberDefinition '[DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr c);'
[void][SU.M]::SetThreadDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
$UIA = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]
Remove-Item $Root -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $Root, $shots | Out-Null
$script:failed = 0
function Say($t) { Write-Host $t }
function Check([bool]$good, [string]$what) { if (-not $good) { $script:failed++ }; Say ("  {0}  {1}" -f $(if ($good) { 'ok  ' } else { 'FAIL' }), $what) }
function Nap([int]$ms) { Start-Sleep -Milliseconds $ms }
function Json($file) { Get-Content $file -Raw -Encoding UTF8 | ConvertFrom-Json }

# The copy's Settings window, once it is there (at most 20 s).
function SettingsOf($proc) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ($UIA::ProcessIdProperty), $proc.Id
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ($t.Elapsed.TotalSeconds -lt 20) {
    foreach ($w in $UIA::RootElement.FindAll($Tree::Children, $cond)) { if ($w.Current.Name -like '*settings*') { return $w } }
    Nap 250
  }
}
# The first element of the window, or of anything else of the copy's (a dialog may be a window of its own), with
# that name and, if given, that pattern: a row's words carry the same name as its button.
function Named($proc, $window, [string]$name, $pattern = $null) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ($UIA::NameProperty), $name
  $mine = New-Object System.Windows.Automation.PropertyCondition ($UIA::ProcessIdProperty), $proc.Id
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ($t.Elapsed.TotalSeconds -lt 8) {
    foreach ($w in @($window) + @($UIA::RootElement.FindAll($Tree::Children, $mine))) {
      foreach ($e in $w.FindAll($Tree::Descendants, $cond)) {
        if (-not $pattern -or $e.GetSupportedPatterns() -contains $pattern) { return $e }
      }
    }
    Nap 250
  }
}
$Invoke = [System.Windows.Automation.InvokePattern]::Pattern
$Toggle = [System.Windows.Automation.TogglePattern]::Pattern
function Press($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Flip($e) { $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
function Picture($window, [string]$name) {
  $r = $window.Current.BoundingRectangle
  $b = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
  $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $b.Size); $g.Dispose()
  $b.Save((Join-Path $shots "$name.png")); $b.Dispose()
}
function Ended($proc, [int]$seconds) { $proc.WaitForExit($seconds * 1000) }
# A data folder like Gu's, with the first start done.
function Profile([string]$name) {
  $d = Join-Path $Root $name
  New-Item -ItemType Directory $d | Out-Null
  foreach ($f in 'settings.json', 'layout.json', 'apps.json') { Copy-Item (Join-Path $env:LOCALAPPDATA "Launchpad\$f") $d -ErrorAction SilentlyContinue }
  Copy-Item (Join-Path $env:LOCALAPPDATA 'Launchpad\icons') (Join-Path $d 'icons') -Recurse
  $d
}
$procs = @()
try {
  Say 'A first start'
  $first = Join-Path $Root 'first'; New-Item -ItemType Directory $first | Out-Null
  $p = Start-Process $exe -ArgumentList '--data', "`"$first`"" -PassThru; $procs += $p
  $win = SettingsOf $p
  Check ([bool]$win) 'Settings opens'
  if ($win) {
    Nap 2500; Picture $win 'first-start'
    # Kept only when another one than Ctrl+Alt+Space was taken.
    $prefs = Join-Path $first 'preferences.json'
    $keys = if (Test-Path $prefs) { (Json $prefs).Shortcuts.Open } else { $null }
    $inUse = [bool](Named $p $win 'Already in use')
    Check (-not $inUse) "a free shortcut: $(if ($keys) { "$keys (Ctrl+Alt+Space was taken)" } else { 'Ctrl+Alt+Space' }); Already in use shown: $inUse"
    $s = Json (Join-Path $first 'settings.json')
    $everything = [bool](Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\Everything' -ErrorAction SilentlyContinue) -or (Test-Path "$env:ProgramFiles\Everything\Everything.exe")
    Check ($s.ThisPc -eq $everything) "This PC is $(if ($s.ThisPc) { 'on' } else { 'off' }), Everything installed: $everything"
    Check ($s.FirstRunDone -and $s.ExplorerMenu -and -not $s.StartMenuMade) 'first start noted, Explorer menu on, no Start menu entry made by a trial copy'
  }
  & $open --data $first --quit
  Check (Ended $p 10) 'it quits'

  Say 'A damaged settings file beside a layout'
  $broken = Profile 'broken'
  '{ "icons": ' | Set-Content (Join-Path $broken 'settings.json')
  $p = Start-Process $exe -ArgumentList '--data', "`"$broken`"" -PassThru; $procs += $p
  Nap 6000
  $mine = New-Object System.Windows.Automation.PropertyCondition ($UIA::ProcessIdProperty), $p.Id
  $settings = @($UIA::RootElement.FindAll($Tree::Children, $mine) | Where-Object { $_.Current.Name -like '*settings*' })
  $s = Json (Join-Path $broken 'settings.json')
  Check ($settings.Count -eq 0 -and $s.FirstRunDone -and $s.StartMenuMade) 'not taken for a first start: no Settings, and the settings are written again'
  Check ((Get-Content (Join-Path $broken 'error.log') -Raw -ErrorAction SilentlyContinue) -match 'settings.json') 'it says so in error.log'
  & $open --data $broken --quit
  Check (Ended $p 10) 'it quits'

  Say 'Remove from this PC, keeping layout and settings'
  $keep = Profile 'keep'
  $p = Start-Process $exe -ArgumentList '--data', "`"$keep`"", '--settings', 'General' -PassThru; $procs += $p
  $win = SettingsOf $p; Nap 2000
  Press (Named $p $win 'Remove from this PC' $Invoke); Nap 1500
  $switch = Named $p $win 'Delete layout and settings too' $Toggle
  Check ([bool]$switch) 'the dialog asks, with its switch'
  Picture $win 'remove-dialog'
  Check ($switch -and $switch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'Off') 'the switch is off at first'
  Press (Named $p $win 'Remove' $Invoke)
  Check ((Ended $p 10) -and $p.ExitCode -eq 0) "it quits (code $($p.ExitCode))"
  Nap 3000
  Check ((Test-Path (Join-Path $keep 'layout.json')) -and -not (Json (Join-Path $keep 'settings.json')).FirstRunDone) 'its layout is still there, and a start after it is a first one'

  Say 'Remove from this PC, deleting layout and settings'
  $gone = Profile 'delete'
  $p = Start-Process $exe -ArgumentList '--data', "`"$gone`"", '--settings', 'General' -PassThru; $procs += $p
  $win = SettingsOf $p; Nap 2000
  Press (Named $p $win 'Remove from this PC' $Invoke); Nap 1500
  Flip (Named $p $win 'Delete layout and settings too' $Toggle); Nap 500
  Picture $win 'remove-dialog-on'
  Press (Named $p $win 'Remove' $Invoke)
  Check ((Ended $p 10) -and $p.ExitCode -eq 0) "it quits (code $($p.ExitCode))"
  $t = [Diagnostics.Stopwatch]::StartNew(); while ((Test-Path $gone) -and $t.Elapsed.TotalSeconds -lt 20) { Nap 250 }
  Check (-not (Test-Path $gone)) ("its data folder went to the Recycle Bin, {0:N1} s after" -f $t.Elapsed.TotalSeconds)

  Say 'Only a folder of Launchpad''s own is deleted'
  $other = Join-Path $Root 'not-launchpad'; New-Item -ItemType Directory $other | Out-Null
  '{}' | Set-Content (Join-Path $other 'settings.json'); 'x' | Set-Content (Join-Path $other 'notes.docx')
  $own = Join-Path $Root 'launchpad-own'; New-Item -ItemType Directory (Join-Path $own 'icons') -Force | Out-Null
  '{}' | Set-Content (Join-Path $own 'layout.json'); 'x' | Set-Content (Join-Path $own 'error.log')
  $f = Start-Process $exe -ArgumentList '--forget', '999999', "`"$other`"", "`"$own`"" -PassThru -Wait
  Check ((Test-Path (Join-Path $other 'notes.docx')) -and -not (Test-Path $own)) "a folder with a file of the user's is kept, Launchpad's own goes (code $($f.ExitCode))"
}
catch { $script:failed++; Say "STOPPED: $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))" }
finally {
  foreach ($p in $procs) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Say "  a test copy was still running: ended" } }
  foreach ($d in 'first', 'keep', 'broken') { $err = Join-Path $Root "$d\error.log"; if (Test-Path $err) { Say "  $d's error.log:"; Get-Content $err | Select-String -NotMatch '^\s+at ' | ForEach-Object { Say "    $_" } } }
  Say "  failed: $($script:failed)"
}
