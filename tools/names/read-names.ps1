param(
  [string]$Apps = (Join-Path $env:LOCALAPPDATA 'Launchpad\apps.json'),
  [string]$Out = (Join-Path $PSScriptRoot 'windows.tsv'),
  [string]$MakePri = ''
)
# Reads the names of Windows' own apps in English and in Simplified Chinese from Windows itself, for the
# search to find an app by either name (计算器 finds Calculator, Calculator finds 计算器). Writes one line
# per app: its key, the English name, the Chinese name. make.cs turns it, with more.tsv, into
# Search/OtherNames.Data.cs.
#   Store apps: the name the app's manifest points to, from its resources.pri and from its Chinese language
#   pack's, read with makepri.exe from the Windows SDK (Windows itself gives a Store app's name only in the
#   language Windows is in). Keyed app:<family>!<app>.
#   Classic tools: the shortcuts Start lists with a localized name (desktop.ini's [LocalizedFileNames]),
#   read in each language through SHLoadIndirectString. Keyed file:<program> when the shortcut runs its
#   program without arguments, else by the app's id.
# Needs the apps Launchpad last read (apps.json), Windows' Chinese language pack, and the Windows SDK.
# From the project folder:  pwsh -NoProfile -File tools\names\read-names.ps1
$ErrorActionPreference = 'Stop'
if (-not $MakePri) {
  # Where the SDK says it is installed, or its usual folder.
  $kits = @('HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows Kits\Installed Roots' |
    ForEach-Object { (Get-ItemProperty $_ -ErrorAction SilentlyContinue).KitsRoot10 }) + (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10')
  $MakePri = Get-ChildItem ($kits | Where-Object { $_ -and (Test-Path (Join-Path $_ 'bin')) } | ForEach-Object { Join-Path $_ 'bin' }) -Recurse -Filter makepri.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $MakePri) { throw 'makepri.exe (Windows SDK) not found: pass -MakePri' }
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class NamesNative {
  [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string src, StringBuilder outBuf, int cch, IntPtr reserved);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetThreadPreferredUILanguages(uint flags, string langs, out uint n);
  /// <summary>A resource string in one language; null when Windows has none for it.</summary>
  public static string Load(string source, string language) {
    uint n; SetThreadPreferredUILanguages(8, language + "\0\0", out n);
    try { var b = new StringBuilder(1024); return SHLoadIndirectString(source, b, 1024, IntPtr.Zero) == 0 ? b.ToString() : null; }
    finally { SetThreadPreferredUILanguages(8, null, out n); }
  }
}
'@
$work = Join-Path ([IO.Path]::GetTempPath()) "launchpad-names-$PID"
New-Item -ItemType Directory $work | Out-Null
$dumps = @{}
# The strings of a resources.pri: NamedResource uri -> qualifiers -> value.
function Strings([string]$pri) {
  if ($dumps.ContainsKey($pri)) { return $dumps[$pri] }
  $xml = Join-Path $work "$($dumps.Count).xml"
  & $MakePri dump /if $pri /of $xml /o /dt detailed | Out-Null
  $map = @{}
  if (Test-Path $xml) {
    $reader = [Xml.XmlReader]::Create($xml)
    # Each Candidate lists its qualifiers (Language EN-US, ZH-HANS-CN) before its Value; the Decision's own
    # qualifier sets come before the candidates and are skipped.
    $uri = $null; $qual = $null; $open = $false
    while ($reader.Read()) {
      if ($reader.NodeType -ne 'Element') { continue }
      if ($reader.Name -eq 'NamedResource') { $uri = $reader.GetAttribute('uri'); $open = $false }
      elseif ($reader.Name -eq 'Candidate') { $qual = ''; $open = $true }
      elseif ($reader.Name -eq 'Qualifier' -and $open) { $qual += " $($reader.GetAttribute('name'))-$($reader.GetAttribute('value'))" }
      elseif ($reader.Name -eq 'Value' -and $uri -and $open) {
        $open = $false
        $v = $reader.ReadElementContentAsString()
        if (-not $map.ContainsKey($uri)) { $map[$uri] = @{} }
        $map[$uri]["$qual"] = $v
      }
    }
    $reader.Close()
  }
  $dumps[$pri] = $map
  return $map
}
# The string in the first of the languages given that has one (EN-US before EN-GB, whose "Windows Back up"
# isn't the name shown here).
function Pick($map, [string]$path, [string[]]$langs) {
  foreach ($uri in $map.Keys) {
    if (-not $uri.TrimEnd('/').EndsWith('/' + $path, [StringComparison]::OrdinalIgnoreCase)) { continue }
    foreach ($lang in $langs) {
      foreach ($q in $map[$uri].Keys) { if ($q -match "Language-$lang(\s|$)") { return $map[$uri][$q] } }
    }
  }
  return $null
}
$English = 'EN-US', 'EN', 'EN-[A-Z]+'
$Chinese = 'ZH-HANS-CN', 'ZH-CN', 'ZH-HANS', 'ZH-HANS-[A-Z]+'
$data = Get-Content $Apps -Raw -Encoding utf8 | ConvertFrom-Json
$lines = New-Object System.Collections.Generic.List[string]
$seen = @{}
function Add([string]$key, [string]$en, [string]$zh) {
  if (-not $en -or -not $zh -or $en -eq $zh -or $seen.ContainsKey($key)) { return }
  $seen[$key] = 1
  $lines.Add("$key`t$($en.Trim())`t$($zh.Trim())")
}
$packages = @{}
foreach ($p in Get-AppxPackage -PackageTypeFilter Main) { $packages[$p.PackageFamilyName] = $p }
$packs = @{}
foreach ($p in Get-AppxPackage -PackageTypeFilter Resource) {
  if ($p.ResourceId -match 'language-zh-(hans|cn)') { $packs[$p.PackageFamilyName] = $p }
}
foreach ($app in $data.apps) {
  if ($app.parsing -notmatch '^([^\\!]+)!(.+)$') { continue }
  $family = $Matches[1]; $appId = $Matches[2]
  $pkg = $packages[$family]
  if (-not $pkg) { continue }
  try { [xml]$manifest = Get-Content (Join-Path $pkg.InstallLocation 'AppxManifest.xml') -Raw } catch { continue }
  $entry = @($manifest.Package.Applications.Application) | Where-Object { $_.Id -eq $appId } | Select-Object -First 1
  $display = $entry.VisualElements.DisplayName
  if (-not $display -or -not $display.StartsWith('ms-resource:')) { continue }
  $path = $display.Substring(12)
  if ($path.StartsWith('//')) { $path = ($path.TrimStart('/') -split '/', 2)[1] }
  elseif ($path.StartsWith('/')) { $path = $path.TrimStart('/') }
  elseif (-not $path.Contains('/')) { $path = "Resources/$path" }
  $main = Join-Path $pkg.InstallLocation 'resources.pri'
  if (-not (Test-Path $main)) { continue }
  $en = Pick (Strings $main) $path $English
  $zh = Pick (Strings $main) $path $Chinese
  if (-not $zh -and $packs[$family]) {
    $packPri = Join-Path $packs[$family].InstallLocation 'resources.pri'
    if (Test-Path $packPri) { $zh = Pick (Strings $packPri) $path $Chinese }
  }
  if (-not $en) { $en = $app.name }
  Add "app:$($app.parsing)" $en $zh
}
$shell = New-Object -ComObject WScript.Shell
foreach ($root in (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'), (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs')) {
  foreach ($ini in Get-ChildItem $root -Recurse -Filter desktop.ini -Force -ErrorAction SilentlyContinue) {
    $inNames = $false
    foreach ($line in Get-Content $ini.FullName -ErrorAction SilentlyContinue) {
      if ($line -match '^\s*\[(.+)\]') { $inNames = $Matches[1] -eq 'LocalizedFileNames'; continue }
      if (-not $inNames -or $line -notmatch '^(.+?\.lnk)=(@.+)$') { continue }
      $file = Join-Path $ini.DirectoryName $Matches[1]; $source = $Matches[2]
      if (-not (Test-Path $file)) { continue }
      $link = $shell.CreateShortcut($file)
      $en = [NamesNative]::Load($source, 'en-US'); $zh = [NamesNative]::Load($source, 'zh-CN')
      $program = [IO.Path]::GetFileName($link.TargetPath).ToLowerInvariant()
      if ($program -and -not $link.Arguments.Trim()) { Add "file:$program" $en $zh; continue }
      $shown = [IO.Path]::GetFileNameWithoutExtension($file)
      $app = $data.apps | Where-Object { $_.name -eq $shown -or $_.name -eq $en } | Select-Object -First 1
      if ($app) { Add "app:$($app.parsing)" $en $zh }
    }
  }
}
Remove-Item $work -Recurse -Force
$lines | Sort-Object | Set-Content $Out -Encoding utf8
"$($lines.Count) apps with names in both languages, written to $Out"
# The Chinese names written by hand in more.tsv for Store apps: each should be in the app's Chinese language pack.
foreach ($line in Get-Content (Join-Path $PSScriptRoot 'more.tsv') -Encoding utf8) {
  if ($line.StartsWith('#') -or $line -notmatch '^app:([^!\t]+)![^\t]*\t[^\t]*\t([^\t]+)') { continue }
  $family = $Matches[1]; $zh = $Matches[2]
  $where = if ($packs[$family]) { $packs[$family].InstallLocation } elseif ($packages[$family]) { $packages[$family].InstallLocation }
  if (-not $where -or -not (Test-Path (Join-Path $where 'resources.pri'))) { "  nothing to check against: $zh ($family)"; continue }
  $bytes = [IO.File]::ReadAllBytes((Join-Path $where 'resources.pri'))
  $text = [Text.Encoding]::Unicode.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
  "  $(if ($text.Contains($zh)) { 'in its resources' } else { 'NOT IN ITS RESOURCES' }): $zh ($family)"
}
