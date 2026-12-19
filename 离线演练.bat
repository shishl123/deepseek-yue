@echo off
chcp 65001 >nul
rem 离线演练：回放 fixtures 里的真实快照，不连网、不碰线上池。
rem 用法：离线演练.bat [fixture]   默认 fixtures\status-locked.json
cd /d "%~dp0"
set "FIX=%~1"
if "%FIX%"=="" set "FIX=fixtures\status-locked.json"
echo fixture: %FIX%
start "" "%~dp0DeepSeekPet.exe" --fixture "%~dp0%FIX%" --demo-lock
