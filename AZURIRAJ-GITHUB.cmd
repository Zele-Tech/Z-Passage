@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "PYTHONUTF8=1"
set "PATH=C:\Program Files\Git\cmd;C:\Program Files\GitHub CLI;C:\ZeleTech-msys-clangarm64\usr\bin;C:\ZeleTech-msys-ucrt64\usr\bin;%PATH%"
cd /d "%~dp0"
set "PYTHON=C:\ZeleTech-msys-clangarm64\clangarm64\bin\python.exe"
if not exist "%PYTHON%" set "PYTHON=C:\ZeleTech-msys-ucrt64\ucrt64\bin\python.exe"
if not exist "%PYTHON%" set "PYTHON=python"
"%PYTHON%" "%~dp0tools\GitHub-Draft.py"
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" echo GitHub draft preparation stopped. No force push or public release used.
pause
exit /b %RC%
