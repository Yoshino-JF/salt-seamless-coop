@echo off
set PW=
set /p PW=请输入房间密码（两台电脑要一致；直接回车沿用上次的）:
if "%PW%"=="" (
  "%~dp0SaltCoop.exe" --profile guest --join --transport steam
) else (
  "%~dp0SaltCoop.exe" --profile guest --join --transport steam --password "%PW%"
)
if errorlevel 1 pause
