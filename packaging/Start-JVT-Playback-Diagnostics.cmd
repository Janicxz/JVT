@echo off
setlocal
set "JVT_FLYLEAF_SOFTWARE_TEST="
set "JVT_FLYLEAF_DIAGNOSTIC="
echo.
echo JVT playback diagnostics. Close other JVT windows before testing.
echo.
echo   1  Software video decoding, normal graphics renderer and audio
echo   2  Normal graphics, playback audio disabled
echo   3  Software graphics renderer and decoding, audio enabled if available
echo   4  Software graphics renderer and decoding, playback audio disabled
echo   Q  Quit
echo.
choice /C 1234Q /N /M "Pick a mode: "
if errorlevel 5 exit /b
if errorlevel 4 (
    set "JVT_FLYLEAF_SOFTWARE_TEST=1"
    goto launch
)
if errorlevel 3 (
    set "JVT_FLYLEAF_DIAGNOSTIC=warp"
    goto launch
)
if errorlevel 2 (
    set "JVT_FLYLEAF_DIAGNOSTIC=no-audio"
    goto launch
)
if errorlevel 1 set "JVT_FLYLEAF_DIAGNOSTIC=software-decode"
:launch
start "" /D "%~dp0" "%~dp0JVTWpf.exe"
