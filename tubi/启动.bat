@echo off
setlocal enabledelayedexpansion
title Tubi Image Compare Launcher
set "PAGE="
for %%F in ("%~dp0*.html") do (
  if not defined PAGE set "PAGE=%%~fF"
)
if not defined PAGE (
  echo [ERROR] App html file not found next to this launcher.
  pause
  exit /b 1
)
set "EDGE=%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"
if not exist "%EDGE%" set "EDGE=%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"
set "TUBI_PAGE=!PAGE!"
set "TUBI_EDGE=!EDGE!"
set "TUBI_PROFILE=!LOCALAPPDATA!\TubiCompare\EdgeProfile"
powershell -NoProfile -ExecutionPolicy Bypass -Command "$page=$env:TUBI_PAGE; $edge=$env:TUBI_EDGE; $prof=$env:TUBI_PROFILE; if (Test-Path -LiteralPath $edge) { if (-not (Test-Path -LiteralPath $prof)) { New-Item -ItemType Directory -Force -Path $prof | Out-Null }; $uri=([System.Uri]$page).AbsoluteUri; $a=@('--user-data-dir="' + $prof + '"','--no-first-run','--no-default-browser-check','--disable-sync','--disable-features=msEdgeFirstRunExperience,msEdgeSyncPromo,EdgeSyncPromo,msEdgeWindowsAccountSyncConsent',('--app=' + $uri),'--window-size=1220,720'); Start-Process -FilePath $edge -ArgumentList $a } else { Start-Process -FilePath $page }"
if errorlevel 1 start "" "!PAGE!"
exit /b 0
