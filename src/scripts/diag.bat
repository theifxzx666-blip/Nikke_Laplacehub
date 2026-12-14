@echo off
rem ==== Laplacehub diag v3 (ASCII only, no pipes, no for/if blocks) ====
rem Only plain "command >> file" lines. Any earlier version that used
rem ">>file cmd | find" or "for /f" could hang or abort the whole script.
setlocal
cd /d "%~dp0"
set "OUT=%~dp0diag.txt"

> "%OUT%" echo ==== Laplacehub diag v3 ====
>>"%OUT%" echo time: %DATE% %TIME%
>>"%OUT%" echo dir: %CD%
>>"%OUT%" echo arch: %PROCESSOR_ARCHITECTURE%
>>"%OUT%" echo.
>>"%OUT%" echo --- files in this folder (dll / json) ---
>>"%OUT%" dir /b "*.dll"
>>"%OUT%" dir /b "*.json"
>>"%OUT%" echo.
>>"%OUT%" echo --- exe ---
>>"%OUT%" dir "Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- sha256 ---
certutil -hashfile "%~dp0Laplacehub.exe" SHA256 >> "%OUT%" 2>nul
>>"%OUT%" echo.
>>"%OUT%" echo --- timestamps of key files (present = extracted ok) ---
>>"%OUT%" dir "hostfxr.dll" "hostpolicy.dll" "coreclr.dll" "Laplacehub.dll" "Laplacehub.runtimeconfig.json"
>>"%OUT%" echo.
>>"%OUT%" echo --- environment ---
>>"%OUT%" echo TEMP=%TEMP%
>>"%OUT%" echo LOCALAPPDATA=%LOCALAPPDATA%
>>"%OUT%" dir "%TEMP%\.net"
>>"%OUT%" dir "%SystemRoot%\System32\vcruntime140.dll"
>>"%OUT%" echo.
>>"%OUT%" echo --- launch test: starting now, wait 12s ---
start "" /d "%~dp0" "%~dp0Laplacehub.exe"
ping -n 13 127.0.0.1 > nul
>>"%OUT%" echo process list after 12s:
>>"%OUT%" tasklist /fi "imagename eq Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- zone identifier (blocked-file mark) ---
>>"%OUT%" dir /r "Laplacehub.exe"
>>"%OUT%" echo.
>>"%OUT%" echo --- app logs ---
>>"%OUT%" dir "logs"
if exist "%~dp0logs\startup.log" type "%~dp0logs\startup.log" >> "%OUT%"
if exist "%~dp0logs\diag.txt" type "%~dp0logs\diag.txt" >> "%OUT%"
>>"%OUT%" echo.
>>"%OUT%" echo --- event log: last 5 (Application Error / .NET Runtime) ---
wevtutil qe Application /q:"*[System[(Provider[@Name='Application Error'] or Provider[@Name='.NET Runtime'])]]" /c:5 /rd:true /f:text >> "%OUT%" 2>nul
>>"%OUT%" echo.
>>"%OUT%" echo ==== done ====

echo.
echo diag.txt written to:
echo   %OUT%
echo Please send that file back.
pause
