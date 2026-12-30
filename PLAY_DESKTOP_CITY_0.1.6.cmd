@echo off
setlocal
set "APP=%~dp0releases\0.1.6\DesktopCity.exe"
if not exist "%APP%" (echo Desktop City 0.1.6 not found. & pause & exit /b 1)
start "" "%APP%"
