@echo off
REM Proxy environment variable toggle -> ProxyEnvToggle.exe
"%~dp0..\ProxyEnvToggle.exe" %*
if not "%~1"=="" (
    echo.
    pause
)
