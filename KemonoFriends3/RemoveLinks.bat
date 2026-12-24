@echo off
rem Removes the links that Setup.bat made. Run it before deleting this folder. The game's files stay.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup.ps1" -Remove
set RESULT=%ERRORLEVEL%
pause
exit /b %RESULT%
