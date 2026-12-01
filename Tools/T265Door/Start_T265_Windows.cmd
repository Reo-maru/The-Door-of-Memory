@echo off
setlocal
cd /d "%~dp0..\.."
if not exist ".venv-t265\Scripts\python.exe" (
  echo T265 Python environment was not found.
  echo Follow section 4 in Tools\T265Door\SETUP_JA.txt first.
  pause
  exit /b 1
)
".venv-t265\Scripts\python.exe" "Tools\T265Door\t265_bridge.py"
echo T265 bridge stopped. Recalibrate the door after restarting.
pause
