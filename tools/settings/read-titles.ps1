param([Parameter(Mandatory)][string]$Out)
# Opens each ms-settings page in turn and writes its breadcrumb as Windows shows it (the large texts at
# the top of the Settings window), so the search bar's list (pages.tsv) uses Windows' own names and only
# addresses that open their page. No keys or clicks; only the Settings window is opened, so close it
# afterwards if it wasn't open before. Run it through tools\frames\waitidle.ps1 with -Out <file>.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$UIA = [System.Windows.Automation.AutomationElement]; $Tree = [System.Windows.Automation.TreeScope]
$uris = @(
  'display','nightlight','sound','apps-volume','notifications','quiethours','focus','powersleep','batterysaver','storagesense',
  'multitasking','clipboard','remotedesktop','about','recovery','activation','troubleshoot','optionalfeatures','developers',
  'bluetooth','printers','mousetouchpad','devices-touchpad','pen','autoplay','usb','camera','mobile-devices',
  'network','network-wifi','network-ethernet','network-vpn','network-mobilehotspot','network-airplanemode','network-proxy',
  'personalization','personalization-background','colors','themes','lockscreen','personalization-start','taskbar','fonts',
  'appsfeatures','defaultapps','startupapps',
  'accounts','yourinfo','signinoptions','emailandaccounts','family-group','backup',
  'dateandtime','regionlanguage','typing','speech',
  'gaming-gamebar','gaming-gamemode',
  'easeofaccess','easeofaccess-display','easeofaccess-visualeffects','easeofaccess-mousepointer','easeofaccess-highcontrast','easeofaccess-magnifier','easeofaccess-narrator','easeofaccess-keyboard',
  'privacy','windowsdefender','findmydevice','privacy-location','privacy-microphone','privacy-webcam',
  'windowsupdate','windowsupdate-history'
)
function Crumbs {
  $w = @($UIA::RootElement.FindAll($Tree::Children, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -eq 'ApplicationFrameWindow' -and $_.Current.Name -match '设置|Settings' })[0]
  if (-not $w) { return '' }
  $top = $w.Current.BoundingRectangle.Y
  $texts = $w.FindAll($Tree::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($UIA::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)))
  (@($texts | Where-Object { $_.Current.BoundingRectangle.Height -gt 50 -and $_.Current.BoundingRectangle.Y -lt $top + 260 } | ForEach-Object { $_.Current.Name }) -join ' > ')
}
$lines = foreach ($u in $uris) {
  Start-Process "ms-settings:$u"
  $t = [Diagnostics.Stopwatch]::StartNew(); $c = ''
  Start-Sleep -Milliseconds 900
  while ($t.ElapsedMilliseconds -lt 4000) { $c = Crumbs; if ($c) { break }; Start-Sleep -Milliseconds 200 }
  Start-Sleep -Milliseconds 300; $c = Crumbs
  "$u`t$c"
}
$lines | Set-Content $Out -Encoding utf8
"$($lines.Count) pages read"
