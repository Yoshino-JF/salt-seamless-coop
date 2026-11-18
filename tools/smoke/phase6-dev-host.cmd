@echo off
set /p PW=请输入房间密码（两台电脑要一致）:
set /p SLOT=请输入要进入的存档槽（从 0 开始）:
"%~dp0SaltCoop.exe" --profile dev-host --host --transport steam --password "%PW%" --autoload %SLOT% --dev-boss-blows 10
if errorlevel 1 pause
