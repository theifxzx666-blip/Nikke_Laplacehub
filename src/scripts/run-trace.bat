@echo off
rem ==== Laplacehub run-trace v1 (ASCII only, no pipes to the same file) ====
rem Purpose: when double-clicking Laplacehub.exe shows NOTHING (no window, no error),
rem this batch answers three questions and leaves a single file to send back:
rem   1) is another Laplacehub/hung instance holding the single-instance lock?
rem   2) does the .NET host even start? (COREHOST_TRACE -> host-trace.log)
rem   3) if it starts, does the process stay alive and does it write logs\startup.log?
setlocal
cd /d "%~dp0"
set "OUT=%~dp0run-trace.txt"

> "%OUT%" echo ==== Laplacehub run-trace v1 ====
>>"%OUT%" echo time: %DATE% %TIME%
>>"%OUT%" echo dir: %CD%
>>"%OUT%" echo arch: %PROCESSOR_ARCHITECTURE%
>>"%OUT%" echo.
>>"%OUT%" echo --- 1. already running? (a stale one blocks new starts) ---
>>"%OUT%" tasklist /fi "imagename eq Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- 2. files present in this folder ---
>>"%OUT%" dir "Laplacehub.exe" "Laplacehub.dll" "Laplacehub.runtimeconfig.json" "hostfxr.dll" "hostpolicy.dll" "coreclr.dll"
>>"%OUT%" echo.
>>"%OUT%" echo --- 3. file hash + blocked-file mark (MOTW) ---
certutil -hashfile "%~dp0Laplacehub.exe" SHA256 >> "%OUT%" 2>nul
>>"%OUT%" dir /r "Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- 4. host self-check with COREHOST_TRACE (no window) ---
set COREHOST_TRACE=1
set COREHOST_TRACE_VERBOSITY=4
"%~dp0Laplacehub.exe" --diag-info > "%~dp0host-trace.log" 2>&1
>>"%OUT%" echo self-check exit code: %ERRORLEVEL%
set COREHOST_TRACE=
set COREHOST_TRACE_VERBOSITY=
>>"%OUT%" echo.
>>"%OUT%" echo --- 5. launch normally, check after 15s ---
>>"%OUT%" echo starting now... a window should appear
start "" /d "%~dp0" "%~dp0Laplacehub.exe"
ping -n 16 127.0.0.1 > nul
>>"%OUT%" echo process list after 15s:
>>"%OUT%" tasklist /fi "imagename eq Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- 6. app logs ---
>>"%OUT%" dir "logs"
if exist "%~dp0logs\startup.log" type "%~dp0logs\startup.log" >> "%OUT%"
if exist "%~dp0logs\diag.txt" type "%~dp0logs\diag.txt" >> "%OUT%"
>>"%OUT%" echo.
>>"%OUT%" echo ==== done ====

echo.
echo Report written to:
echo   %OUT%
echo Trace of the .NET host (if it never started the app) is in:
echo   %~dp0host-trace.log
echo.
echo NOTE: the app was launched in step 5. If a window opened, that was the real start.
echo.
pause
