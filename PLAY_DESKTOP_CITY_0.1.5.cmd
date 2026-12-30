@echo off
setlocal
set "APP=%~dp0releases\0.1.5\DesktopCity.exe"
if not exist "%APP%" (echo Desktop City 0.1.5 not found. & pause & exit /b 1)
start "" "%APP%"
