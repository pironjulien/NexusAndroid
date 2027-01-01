@echo off
rem Stop hook of the Antigravity plugin (hooks.json): tells the NexusAndroid service installed on this PC that the turn
rem is over, so the app it opened in the background goes to who asks for it (NexusAndroid.exe --hook antigravity).
rem Same engine file as start.cmd. Without an engine: nothing to tell. The answer is always {}: an older engine, which
rem does not know --hook, prints its help.
setlocal
set "STATE=%USERPROFILE%\.nexus\nexus-android"
set "ENGINE="
if exist "%STATE%\engine.txt" set /p ENGINE=<"%STATE%\engine.txt"
if not defined ENGINE goto none
if not "%ENGINE:~1,1%"==":" if not "%ENGINE:~0,2%"=="\\" set "ENGINE=%STATE%\%ENGINE%"
if not exist "%ENGINE%" goto none
"%ENGINE%" --hook antigravity >nul 2>nul
:none
echo {}
exit /b 0
