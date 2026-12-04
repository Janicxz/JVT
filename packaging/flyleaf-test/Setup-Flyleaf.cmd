@echo off
setlocal DisableDelayedExpansion
if not exist "%~dp0JVT-FLYLEAF-TEST.txt" (
  echo This setup must be run from the extracted JVT Flyleaf test build.
  exit /b 1
)
set "WORK=%TEMP%\JVT-Flyleaf-%RANDOM%-%RANDOM%"
mkdir "%WORK%" || goto failed
set "JVT_FLYLEAF_ARCHIVE=%WORK%\Flyleaf.7z"
set "NATIVE=%~dp0ffmpeg\playback-flyleaf-x64"
echo Downloading checksum-pinned Flyleaf FFmpeg playback libraries...
curl.exe --fail --location --retry 2 --max-time 120 --silent --show-error ^
  "https://github.com/SuRGeoNix/Flyleaf/releases/download/v3.11.3/Flyleaf_v3.11.3.7z" ^
  --output "%JVT_FLYLEAF_ARCHIVE%"
if errorlevel 1 goto failed
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $sha=[Security.Cryptography.SHA256]::Create(); $file=[IO.File]::OpenRead($env:JVT_FLYLEAF_ARCHIVE); try { $hash=[BitConverter]::ToString($sha.ComputeHash($file)).Replace('-','') } finally { $file.Dispose(); $sha.Dispose() }; if ($hash -ine '1280cb89c6c5bc6d7d776152274167651c92a0b83fc1507e7106c6cdee3b1d18') { throw 'Flyleaf archive checksum did not match' }"
if errorlevel 1 goto failed
tar.exe -xf "%JVT_FLYLEAF_ARCHIVE%" -C "%WORK%" FFmpeg
if errorlevel 1 (
  where.exe 7z.exe >nul 2>nul
  if errorlevel 1 goto failed
  7z.exe x "%JVT_FLYLEAF_ARCHIVE%" "-o%WORK%" "FFmpeg\*.dll" -y >nul
  if errorlevel 1 goto failed
)
for %%f in (avcodec-63.dll avdevice-63.dll avfilter-12.dll avformat-63.dll avutil-61.dll swresample-7.dll swscale-10.dll) do (
  if not exist "%WORK%\FFmpeg\%%f" goto failed
)
if not exist "%NATIVE%" mkdir "%NATIVE%"
for %%f in (avcodec-63.dll avdevice-63.dll avfilter-12.dll avformat-63.dll avutil-61.dll swresample-7.dll swscale-10.dll) do (
  copy /y "%WORK%\FFmpeg\%%f" "%NATIVE%\%%f" >nul
  if errorlevel 1 goto failed
)
rmdir /s /q "%WORK%"
echo Playback libraries ready. Run Start-JVT-Flyleaf.cmd.
if not "%JVT_FLYLEAF_NO_PAUSE%"=="1" pause
exit /b 0

:failed
if defined WORK if exist "%WORK%" rmdir /s /q "%WORK%"
echo Setup did not finish. See TEST-BUILD-README.txt for manual installation.
if not "%JVT_FLYLEAF_NO_PAUSE%"=="1" pause
exit /b 1
