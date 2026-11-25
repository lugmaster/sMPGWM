@echo off
cd /d "%~dp0"
if exist ".venv\Scripts\python.exe" (
    ".venv\Scripts\python.exe" -B -u serve.py %*
) else (
    python -B -u serve.py %*
)
if errorlevel 1 pause
