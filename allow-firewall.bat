@echo off
rem Lets RDiscord through Windows Firewall on every network type (including "Public",
rem which is what Windows usually calls an offline network). Right-click > Run as administrator.
cd /d "%~dp0"
net session >nul 2>&1
if errorlevel 1 (
  echo Please right-click allow-firewall.bat and choose "Run as administrator".
  pause
  exit /b 1
)
netsh advfirewall firewall delete rule name="RDiscord" >nul 2>&1
netsh advfirewall firewall add rule name="RDiscord" dir=in action=allow program="%~dp0RDiscord.exe" enable=yes profile=any
netsh advfirewall firewall add rule name="RDiscord" dir=in action=allow protocol=TCP localport=3000-3008 enable=yes profile=any
netsh advfirewall firewall add rule name="RDiscord" dir=in action=allow protocol=UDP localport=41234 enable=yes profile=any
echo.
echo Done. RDiscord is allowed through the firewall.
pause
