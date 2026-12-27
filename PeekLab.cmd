@echo off
rem For developers: starts the PeekLab that was built in this folder. Players get PeekLab.exe.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-panel.ps1" %*
if errorlevel 1 pause
