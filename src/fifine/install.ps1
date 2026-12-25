# Copies the plugin into fifine Control Deck (or another brand of the same app, such as Mirabox).
$ErrorActionPreference = 'Stop'
$id = 'com.monkeyman6429.fullscreenmedia.sdPlugin'
$root = "$env:APPDATA\HotSpot\StreamDock"
if (-not (Test-Path $root)) { Write-Host "Couldn't find $root. Install and open your deck software once, then try again." -ForegroundColor Yellow; exit 1 }
if (Get-Process FullScreenMedia -ErrorAction SilentlyContinue) {
    Write-Host 'Your deck software is still running. Quit it completely (right-click its tray icon > Quit), then run this again.' -ForegroundColor Yellow; exit 1
}
New-Item -ItemType Directory -Force "$root\plugins\$id" | Out-Null
Copy-Item "$PSScriptRoot\$id\*" "$root\plugins\$id" -Recurse -Force
Write-Host 'Installed. Open your deck software again and look for "Full Screen Media" in the action list.' -ForegroundColor Green
