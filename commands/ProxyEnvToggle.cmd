@echo off
REM ============================================================
REM  ProxyEnvToggle.exe - proxy environment variable switch
REM  (HKCU:\Environment)
REM
REM    ProxyEnvToggle.cmd                  open GUI
REM    ProxyEnvToggle.cmd Toggle           toggle ON / OFF
REM    ProxyEnvToggle.cmd On               enable
REM    ProxyEnvToggle.cmd Off              disable
REM    ProxyEnvToggle.cmd Status           show status
REM ============================================================
"%~dp0..\ProxyEnvToggle.exe" %*
if not "%~1"=="" (
    echo.
    pause
)
