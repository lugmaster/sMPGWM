@echo off
cd /d "%~dp0"
echo Starting the local universe editor. Keep this window open while using the browser.
if exist ".venv\Scripts\python.exe" (
    ".venv\Scripts\python.exe" -B -u serve.py %*
) else (
    python -B -u serve.py %*
)
if errorlevel 1 pause
