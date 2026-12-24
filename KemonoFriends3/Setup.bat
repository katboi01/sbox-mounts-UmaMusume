@echo off
rem Links the game's files to this mount. Double-click it once after installing.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup.ps1" %*
set RESULT=%ERRORLEVEL%
pause
exit /b %RESULT%
