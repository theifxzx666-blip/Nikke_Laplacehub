@echo off
rem ==== retry: fix "double-click shows nothing" for the single-file build ====
rem Single-file apps unpack native libs into %TEMP%\.net\<app>. If that cache got
rem locked / quarantined / partially written, the next start dies silently with no window.
rem This clears that cache, points the unpack dir at a fresh writable folder, then starts.
setlocal
cd /d "%~dp0"

echo [1/3] clearing old unpack cache: %TEMP%\.net\Laplacehub
if exist "%TEMP%\.net\Laplacehub" rmdir /s /q "%TEMP%\.net\Laplacehub" 2>nul

echo [2/3] using fresh unpack dir: %LOCALAPPDATA%\Laplacehub\extract
set "DOTNET_BUNDLE_EXTRACT_BASE_DIR=%LOCALAPPDATA%\Laplacehub\extract"
if not exist "%DOTNET_BUNDLE_EXTRACT_BASE_DIR%" mkdir "%DOTNET_BUNDLE_EXTRACT_BASE_DIR%" 2>nul

echo [3/3] starting Laplacehub.exe
start "" "%~dp0Laplacehub.exe"

timeout /t 10 /nobreak >nul
tasklist /fi "imagename eq Laplacehub.exe" 2>nul | find /i "Laplacehub.exe" >nul && (
  echo OK: process is running.
) || (
  echo FAILED: still not running. Run diag.bat and send diag.txt back.
)
echo.
echo If it started, logs are in: %~dp0logs\startup.log
pause
