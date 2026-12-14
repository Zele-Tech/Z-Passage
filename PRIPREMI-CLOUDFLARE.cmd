@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PYTHONUTF8=1"
set "PATH=C:\Program Files\OpenSSL-Win64\bin;C:\Program Files\OpenSSL-Win64-ARM64\bin;C:\Program Files\OpenSSL-Win64-ARM\bin;C:\ZeleTech-msys-clangarm64\clangarm64\bin;C:\ZeleTech-msys-ucrt64\ucrt64\bin;C:\Program Files\Git\cmd;C:\Program Files\GitHub CLI;C:\ZeleTech-msys-clangarm64\usr\bin;C:\ZeleTech-msys-ucrt64\usr\bin;%PATH%"
cd /d "%~dp0"
set "PYTHON=C:\ZeleTech-msys-clangarm64\clangarm64\bin\python.exe"
if not exist "%PYTHON%" set "PYTHON=C:\ZeleTech-msys-ucrt64\ucrt64\bin\python.exe"
if not exist "%PYTHON%" set "PYTHON=python"
"%PYTHON%" "%~dp0tools\Prepare-Cloudflare.py"
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" echo Cloudflare local preparation stopped. Nothing was uploaded.
pause
exit /b %RC%
