@echo off
cd /d "%~dp0"
"C:\Program Files\Blender Foundation\Blender 5.3\5.3\python\bin\python.exe" serve.py %*
pause
