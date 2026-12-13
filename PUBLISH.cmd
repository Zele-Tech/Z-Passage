@echo off
python "%~dp0tools\Publish-Release.py" %*
exit /b %ERRORLEVEL%
