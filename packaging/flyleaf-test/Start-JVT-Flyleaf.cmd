@echo off
setlocal DisableDelayedExpansion
if not exist "%~dp0ffmpeg\playback-flyleaf-x64\avcodec-63.dll" (
  echo Run Setup-Flyleaf.cmd first.
  pause
  exit /b 1
)
start "" "%~dp0JVTWpf.exe" --evaluate-playback
