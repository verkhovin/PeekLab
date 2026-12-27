@echo off
rem Double-click to start PeekLab.
if not exist "%~dp0scripts\start-panel.ps1" (
    echo Unpack the whole zip first: right-click it and choose "Extract All". Then start PeekLab from the new folder.
    pause
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-panel.ps1" %*
if errorlevel 1 pause
