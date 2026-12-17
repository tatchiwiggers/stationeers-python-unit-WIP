<#
  Python Unit installer for Stationeers (Windows).

  Does everything needed on a gaming PC, no programming tools required:
    1. Finds the Stationeers install through Steam.
    2. Installs BepInEx 5.4.23.6 and StationeersLaunchPad 1.3.0 if they are missing.
    3. Copies the Python Unit mod into Documents\My Games\Stationeers\mods.

  Run from the folder that contains this script:
    powershell -ExecutionPolicy Bypass -File .\install.ps1
  Options:
    -GameDir "D:\SteamLibrary\steamapps\common\Stationeers"   use this game folder
    -DryRun                                                    only report what would be done
    -Uninstall                                                 remove the mod (keeps BepInEx/SLP)
#>
param(
  [string]$GameDir = "",
  [switch]$DryRun,
  [switch]$Uninstall
)
$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$BepInExUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip"
$SlpUrl     = "https://github.com/StationeersLaunchPad/StationeersLaunchPad/releases/download/v1.3.0/StationeersLaunchPad-client-v1.3.0.zip"
$ModName    = "PythonUnit"

function Say($msg, $color = "Gray") { Write-Host $msg -ForegroundColor $color }
function Step($msg) { if ($DryRun) { Say "  [dry run] $msg" "Yellow" } else { Say "  $msg" } }

function Find-GameDir {
  $roots = New-Object System.Collections.Generic.List[string]
  foreach ($key in @("HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam")) {
    try {
      $p = Get-ItemProperty -Path $key -ErrorAction Stop
      foreach ($v in @($p.SteamPath, $p.InstallPath)) { if ($v) { $roots.Add(($v -replace "/", "\")) } }
    } catch {}
  }
  $roots.Add("C:\Program Files (x86)\Steam")
  $libs = New-Object System.Collections.Generic.List[string]
  foreach ($r in ($roots | Select-Object -Unique)) {
    $libs.Add($r)
    $vdf = Join-Path $r "steamapps\libraryfolders.vdf"
    if (Test-Path $vdf) {
      foreach ($m in [regex]::Matches((Get-Content $vdf -Raw), '"path"\s+"([^"]+)"')) {
        $libs.Add(($m.Groups[1].Value -replace "\\\\", "\"))
      }
    }
  }
  foreach ($l in ($libs | Select-Object -Unique)) {
    $g = Join-Path $l "steamapps\common\Stationeers"
    if (Test-Path (Join-Path $g "rocketstation.exe")) { return $g }
  }
  return $null
}

function Get-Zip($url, $dest) {
  $tmp = Join-Path $env:TEMP ("pu_" + [IO.Path]::GetFileName($url))
  Step "Downloading $url"
  if (-not $DryRun) {
    Invoke-WebRequest -Uri $url -OutFile $tmp -UseBasicParsing
    Step "Extracting to $dest"
    Expand-Archive -Path $tmp -DestinationPath $dest -Force
    Remove-Item $tmp -Force
  } else { Step "Extracting to $dest" }
}

Say "Python Unit installer" "Cyan"

if (Get-Process -Name "rocketstation" -ErrorAction SilentlyContinue) {
  Say "Stationeers is running. Close the game and run this again." "Red"; exit 1
}

if (-not $GameDir) { $GameDir = Find-GameDir }
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "rocketstation.exe"))) {
  Say "Could not find Stationeers. Run again with -GameDir ""<path to the Stationeers folder>""." "Red"; exit 1
}
Say "Game folder: $GameDir" "Green"

$docs = [Environment]::GetFolderPath("MyDocuments")
$modsDir = Join-Path $docs "My Games\Stationeers\mods"
$modTarget = Join-Path $modsDir $ModName

if ($Uninstall) {
  if (Test-Path $modTarget) { Step "Removing $modTarget"; if (-not $DryRun) { Remove-Item $modTarget -Recurse -Force } }
  else { Say "  Mod not installed." }
  Say "Done. (BepInEx and StationeersLaunchPad were left in place; delete winhttp.dll in the game folder to turn all mods off.)" "Green"
  exit 0
}

# Check we can write into the game folder (Steam folders are usually writable; if not, run as administrator).
if (-not $DryRun) {
  try { $probe = Join-Path $GameDir ".pu_write_test"; Set-Content -Path $probe -Value "x"; Remove-Item $probe -Force }
  catch { Say "No permission to write to the game folder. Right-click PowerShell, 'Run as administrator', and run this again." "Red"; exit 1 }
}

# 1. BepInEx
if (Test-Path (Join-Path $GameDir "BepInEx\core\BepInEx.dll")) { Say "BepInEx: already installed" "Green" }
else { Say "BepInEx: installing"; Get-Zip $BepInExUrl $GameDir }

# 2. StationeersLaunchPad
$plugins = Join-Path $GameDir "BepInEx\plugins"
$slpInstalled = (Test-Path $plugins) -and (Get-ChildItem -Path $plugins -Recurse -Filter "StationeersLaunchPad.dll" -ErrorAction SilentlyContinue)
if ($slpInstalled) { Say "StationeersLaunchPad: already installed" "Green" }
else {
  Say "StationeersLaunchPad: installing"
  if (-not $DryRun) { New-Item -ItemType Directory -Force -Path $plugins | Out-Null }
  Get-Zip $SlpUrl $plugins
}

# 3. The mod (expects a PythonUnit folder next to this script)
$src = Join-Path $PSScriptRoot $ModName
if (-not (Test-Path (Join-Path $src "About\About.xml"))) {
  Say "Mod files not found at $src. Keep install.ps1 next to the PythonUnit folder from the zip." "Red"; exit 1
}
Say "Mod: copying to $modTarget"
if (-not $DryRun) {
  New-Item -ItemType Directory -Force -Path $modsDir | Out-Null
  if (Test-Path $modTarget) { Remove-Item $modTarget -Recurse -Force }
  Copy-Item -Path $src -Destination $modTarget -Recurse
}

Say ""
Say "Done. Start Stationeers from Steam." "Green"
Say "The first launch with BepInEx takes a little longer. In the StationeersLaunchPad window, make sure Python Unit is enabled."
Say "Then load a world, open the code editor on any Integrated Circuit, and start your script with #python."
Say "If anything goes wrong, look for 'PythonUnit' in: $(Join-Path $env:USERPROFILE 'AppData\LocalLow\Rocketwerkz\rocketstation\Player.log')"
