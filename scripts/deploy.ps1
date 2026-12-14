<#
  Build the Python Unit mod and copy it into this PC's Stationeers mods folder.
  The game must be closed (the DLL is locked while it runs).
    powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1
#>
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if (Get-Process -Name "rocketstation" -ErrorAction SilentlyContinue) {
  Write-Host "Stationeers is running. Close the game first." -ForegroundColor Red; exit 1
}

dotnet build (Join-Path $root "src\PythonUnit\PythonUnit.csproj") -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$docs = [Environment]::GetFolderPath("MyDocuments")
$target = Join-Path $docs "My Games\Stationeers\mods\PythonUnit"
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -Path (Join-Path $root "mod\About") -Destination $target -Recurse -Force
Copy-Item -Path (Join-Path $root "src\PythonUnit\bin\Release\netstandard2.1\PythonUnit.dll") -Destination $target -Force
Write-Host "Deployed to $target" -ForegroundColor Green
