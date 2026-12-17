# Builds the mod and creates dist\PythonUnit-v<version>.zip, ready to install on any Windows PC.
# Usage:  powershell -ExecutionPolicy Bypass -File .\scripts\package.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$version = ([xml](Get-Content -Raw "mod\About\About.xml")).ModMetadata.Version
if (-not $version) { $version = [regex]::Match((Get-Content -Raw "mod\About\About.xml"), '<Version>([^<]+)</Version>').Groups[1].Value }

dotnet build src\PythonUnit\PythonUnit.csproj -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$stage = Join-Path ([IO.Path]::GetTempPath()) ("pu-package-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force "$stage\PythonUnit" | Out-Null
Copy-Item -Recurse "mod\About" "$stage\PythonUnit\"
Copy-Item "src\PythonUnit\bin\Release\netstandard2.1\PythonUnit.dll" "$stage\PythonUnit\"
Copy-Item "scripts\install.ps1" "$stage\"
if (Test-Path "LICENSE") { Copy-Item "LICENSE" "$stage\LICENSE.txt" }

$howTo = @"
Python Unit v$version for Stationeers

1. Close Stationeers.
2. Unzip this file anywhere (for example Downloads).
3. In the unzipped folder, right-click empty space > "Open in Terminal" (or open PowerShell there) and run:
     powershell -ExecutionPolicy Bypass -File .\install.ps1
4. Start Stationeers from Steam and enable Python Unit in the StationeersLaunchPad list.
5. Load a world. On any Integrated Circuit, open the code editor and start your script with:
     #python
   The chip then runs Python instead of IC10 MIPS (read/write device pins, if/while/for, math, mem[...]).

The installer finds the game, installs BepInEx and StationeersLaunchPad if needed,
and copies the mod to Documents\My Games\Stationeers\mods\PythonUnit.
To remove the mod:  powershell -ExecutionPolicy Bypass -File .\install.ps1 -Uninstall

Full guide and troubleshooting: https://github.com/tatchiwiggers/stationeers-python-unit
"@
[IO.File]::WriteAllText("$stage\HOW_TO_INSTALL.txt", ($howTo -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $false))

New-Item -ItemType Directory -Force dist | Out-Null
$out = Join-Path $root "dist\PythonUnit-v$version.zip"
if (Test-Path $out) { Remove-Item $out -Confirm:$false }
# Write entries with forward slashes (Compress-Archive in Windows PowerShell 5.1 uses backslashes,
# which some unzip tools turn into odd file names).
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open($out, 'Create')
try {
    Get-ChildItem -Recurse -File $stage | ForEach-Object {
        $name = $_.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $name) | Out-Null
    }
} finally { $zip.Dispose() }
Remove-Item -Recurse -Force $stage -Confirm:$false
Write-Host "Created $out"
