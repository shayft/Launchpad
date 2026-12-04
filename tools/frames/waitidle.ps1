param([int]$IdleSeconds = 60, [int]$MaxMinutes = 55, [Parameter(Mandatory)][string]$Test, [hashtable]$Parameters = @{})
# Waits until nobody has touched the PC for a while, then runs one test script with the named
# parameters given. Frame measurements mean nothing while someone is using the PC, and the tests send
# real input. Example:
#   pwsh -NoProfile -Command "& tools\frames\waitidle.ps1 -Test folderrun.ps1 -Parameters @{ Published = 'D:\temp\lp'; Tag = 'now' }"
Add-Type -Name I -Namespace Idle -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
[DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
'@
function IdleS { $l = New-Object Idle.I+LASTINPUTINFO; $l.cbSize = 8; [void][Idle.I]::GetLastInputInfo([ref]$l); ([Environment]::TickCount - $l.dwTime) / 1000 }
$until = (Get-Date).AddMinutes($MaxMinutes)
while ((IdleS) -lt $IdleSeconds) { if ((Get-Date) -gt $until) { "never idle for $IdleSeconds s"; return }; Start-Sleep -Seconds 5 }
"== $Test at $(Get-Date -Format HH:mm:ss)"
$script = if ([IO.Path]::IsPathRooted($Test)) { $Test } else { Join-Path $PSScriptRoot $Test }
& $script @Parameters
"done at $(Get-Date -Format HH:mm:ss)"
