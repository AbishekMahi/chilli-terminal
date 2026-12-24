@echo off
rem chilli-cli: control Chilli sessions from a console. Exit codes: 0 ok, 1 error, 2 timeout.
setlocal
set "CHILLI_APP=%~dp0app"
if exist "%~dp0current.txt" for /f "usebackq delims=" %%v in ("%~dp0current.txt") do set "CHILLI_APP=%~dp0versions\%%v"
"%CHILLI_APP%\bin\chilli-cli.exe" %*
