@echo off
rem Builds RDiscord.exe with the C# compiler that comes with Windows (.NET Framework 4).
rem No internet, Visual Studio or other installs needed.
setlocal
cd /d "%~dp0"

set "CSC="
if exist "%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not defined CSC if exist "%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not defined CSC (
  echo Could not find the C# compiler ^(csc.exe^).
  echo It is part of .NET Framework 4, which comes with Windows 8, 10 and 11.
  echo Expected it in %WINDIR%\Microsoft.NET\Framework64\v4.0.30319\
  pause
  exit /b 1
)

echo Using %CSC%
"%CSC%" /nologo /target:winexe /optimize+ /out:RDiscord.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo.
  echo Build failed. See the errors above.
  pause
  exit /b 1
)

echo.
echo Done: RDiscord.exe is ready in this folder.
pause
