@echo off
cd /d "%~dp0"
if not exist "build\SimpleRemote-JDK8.jar" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
  if errorlevel 1 (pause & exit /b 1)
)
if defined JDK8_HOME (
  start "" "%JDK8_HOME%\bin\javaw.exe" -jar "build\SimpleRemote-JDK8.jar"
) else (
  start "" javaw.exe -jar "build\SimpleRemote-JDK8.jar"
)
